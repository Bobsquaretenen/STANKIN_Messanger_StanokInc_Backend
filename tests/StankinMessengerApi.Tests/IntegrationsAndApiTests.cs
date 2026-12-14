using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using Npgsql;
using StankinMessengerApi.Services;
using StankinMessengerApi.Tests.Infrastructure;

namespace StankinMessengerApi.Tests;

/// <summary>
/// Категория 5: Интеграционное тестирование и API (3-схемная PostgreSQL БД, persistence storage.story, Excel .xlsx импорт, ConnectionStringHelper, /health).
/// </summary>
[Collection("MessengerSuite")]
[Trait("Category", "Integration")]
public sealed class IntegrationsAndApiTests
{
    private readonly TestWebAppFactory _factory;

    public IntegrationsAndApiTests(TestWebAppFactory factory) => _factory = factory;

    [Fact]
    public async Task HealthEndpoint_ReturnsOkStatus()
    {
        using var client = _factory.CreateClient();
        var res = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostgresThreeSchemaIntegrity_AllOfficialTablesExist()
    {
        var expectedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "identity.users",
            "chat.group_chat",
            "chat.chat_members",
            "chat.message",
            "chat.message_attachments",
            "chat.message_reads",
            "chat.message_reactions",
            "storage.files",
            "storage.story"
        };

        var actualTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var conn = new NpgsqlConnection(_factory.TestConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT table_schema || '.' || table_name
            FROM information_schema.tables
            WHERE table_schema IN ('identity', 'chat', 'storage');
            """;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            actualTables.Add(reader.GetString(0));
        }

        foreach (var table in expectedTables)
        {
            Assert.Contains(table, actualTables);
        }
    }

    [Fact]
    public async Task AdminActivityLog_PersistsInStorageStoryAcrossRequests()
    {
        var admin = await _factory.LoginAsync("admin", "admin123", "admin");
        using var client = _factory.CreateAuthClient(admin.Token);

        // Создаём нового преподавателя -> запись должна попасть в storage.story
        var createRes = await client.PostAsJsonAsync("/api/admin/users", new
        {
            login = "integprof",
            fullName = "Интеграционный Профессор Иванович",
            role = "teacher",
            password = "profpassword1"
        });
        Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);
        var createdId = JsonDocument.Parse(await createRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idUser").GetInt32();

        // Проверяем GET /api/admin/activity
        var actRes = await client.GetAsync("/api/admin/activity?limit=10");
        Assert.Equal(HttpStatusCode.OK, actRes.StatusCode);
        using var actDoc = JsonDocument.Parse(await actRes.Content.ReadAsStringAsync());
        Assert.Contains(actDoc.RootElement.EnumerateArray(),
            e => (e.GetProperty("subtitle").GetString() ?? "").Contains("Интеграционный Профессор"));

        // Удаляем тестового преподавателя -> проверяем запись об удалении
        var delRes = await client.DeleteAsync($"/api/admin/users/{createdId}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);

        var actAfter = await client.GetAsync("/api/admin/activity?limit=5");
        using var actAfterDoc = JsonDocument.Parse(await actAfter.Content.ReadAsStringAsync());
        Assert.Equal("Удаление", actAfterDoc.RootElement[0].GetProperty("action").GetString());
    }

    [Fact]
    public void ConnectionStringHelper_ParsesRenderPostgresUrisAndStandardStrings()
    {
        static string ResolveRaw(string value)
        {
            var prev = Environment.GetEnvironmentVariable("DATABASE_URL");
            try
            {
                Environment.SetEnvironmentVariable("DATABASE_URL", null);
                var cfg = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = value })
                    .Build();
                return ConnectionStringHelper.Resolve(cfg);
            }
            finally
            {
                Environment.SetEnvironmentVariable("DATABASE_URL", prev);
            }
        }

        var renderExternal = ResolveRaw(
            "postgres://stankin_user:p%40ss%23123@dpg-abc123.frankfurt-postgres.render.com/stankin_db");
        var b1 = new NpgsqlConnectionStringBuilder(renderExternal);
        Assert.Equal("dpg-abc123.frankfurt-postgres.render.com", b1.Host);
        Assert.Equal(5432, b1.Port);
        Assert.Equal("stankin_db", b1.Database);
        Assert.Equal("stankin_user", b1.Username);
        Assert.Equal("p@ss#123", b1.Password);
        Assert.Equal(SslMode.Require, b1.SslMode);

        var localUri = ResolveRaw(
            "postgresql://postgres:secret@localhost:5433/stankin_messenger");
        var b2 = new NpgsqlConnectionStringBuilder(localUri);
        Assert.Equal("localhost", b2.Host);
        Assert.Equal(5433, b2.Port);
        Assert.Equal(SslMode.Prefer, b2.SslMode);

        var standard = "Host=localhost;Port=5432;Database=stankin_messenger;Username=postgres;Password=postgres";
        Assert.Equal(standard, ResolveRaw(standard));
    }

    [Fact]
    public async Task ExcelSampleFiles_ParseValidOpenXmlAndImportViaAdminApi()
    {
        var samplesDir = Path.Combine(_factory.RepoRootPath, "import_samples");
        Assert.True(Directory.Exists(samplesDir), "Папка import_samples должна существовать в репозитории.");

        var xlsxFiles = Directory.GetFiles(samplesDir, "*.xlsx").OrderBy(f => f).ToArray();
        Assert.True(xlsxFiles.Length >= 4, $"Ожидается минимум 4 Excel-файла в import_samples, найдено: {xlsxFiles.Length}");

        var admin = await _factory.LoginAsync("admin", "admin123", "admin");
        using var client = _factory.CreateAuthClient(admin.Token);

        int totalImported = 0;
        var seenLogins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in xlsxFiles)
        {
            var rows = ParseXlsxRows(file);
            Assert.True(rows.Count >= 2, $"Файл {Path.GetFileName(file)} должен содержать заголовок и строки студентов.");

            var payloadUsers = new List<object>();
            foreach (var row in rows.Skip(1))
            {
                if (row.Count < 3) continue;
                var fullName = row[0].Trim();
                var login = row[1].Trim();
                var group = row[2].Trim();
                if (string.IsNullOrWhiteSpace(login) || !seenLogins.Add(login)) continue;
                payloadUsers.Add(new { fullName, login, studyGroup = group });
            }

            if (payloadUsers.Count == 0) continue;

            var importRes = await client.PostAsJsonAsync("/api/admin/users/import", new { users = payloadUsers });
            Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
            using var doc = JsonDocument.Parse(await importRes.Content.ReadAsStringAsync());
            var createdCount = doc.RootElement.GetProperty("createdCount").GetInt32();
            var errorsCount = doc.RootElement.GetProperty("errors").GetArrayLength();
            Assert.Equal(0, errorsCount);
            Assert.Equal(payloadUsers.Count, createdCount);
            totalImported += createdCount;
        }

        Assert.True(totalImported >= 10, $"Ожидался успешный импорт студентов из Excel-примеров, импортировано: {totalImported}");

        // Проверяем, что статистика админки отражает импортированные учебные группы
        var statsRes = await client.GetAsync("/api/admin/stats");
        Assert.Equal(HttpStatusCode.OK, statsRes.StatusCode);
        using var statsDoc = JsonDocument.Parse(await statsRes.Content.ReadAsStringAsync());
        Assert.True(statsDoc.RootElement.GetProperty("studyGroups").GetInt32() >= 4);
    }

    private static List<List<string>> ParseXlsxRows(string xlsxPath)
    {
        using var zip = ZipFile.OpenRead(xlsxPath);
        var sharedStrings = new List<string>();
        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry != null)
        {
            using var s = ssEntry.Open();
            var ssDoc = XDocument.Load(s);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            foreach (var si in ssDoc.Descendants(ns + "si"))
            {
                sharedStrings.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
            }
        }

        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml")
                         ?? throw new InvalidOperationException($"Не найден sheet1.xml в {xlsxPath}");
        using var sheetStream = sheetEntry.Open();
        var sheetDoc = XDocument.Load(sheetStream);
        XNamespace sns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        var result = new List<List<string>>();
        foreach (var row in sheetDoc.Descendants(sns + "row"))
        {
            var cells = new List<string>();
            foreach (var c in row.Elements(sns + "c"))
            {
                var type = c.Attribute("t")?.Value;
                string val;
                if (type == "inlineStr")
                {
                    val = string.Concat(c.Descendants(sns + "t").Select(t => t.Value));
                }
                else if (type == "s" && int.TryParse(c.Element(sns + "v")?.Value, out var idx) && idx < sharedStrings.Count)
                {
                    val = sharedStrings[idx];
                }
                else
                {
                    val = c.Element(sns + "v")?.Value ?? string.Empty;
                }
                cells.Add(val);
            }
            if (cells.Count > 0) result.Add(cells);
        }
        return result;
    }
}
