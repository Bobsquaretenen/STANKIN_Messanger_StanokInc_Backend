using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;
using StankinMessengerApi.Services;

namespace StankinMessengerApi.Tests.Infrastructure;

public sealed record AuthSession(string Token, int IdUser, string Login, string Role, string? FullName);

/// <summary>
/// Изолированная тестовая фабрика приложения:
/// 1) Создаёт временную PostgreSQL БД stankin_messenger_test_... (не трогая основную stankin_messenger);
/// 2) Создаёт временную папку загрузок uploads в Temp;
/// 3) Запускает полный ASP.NET Core пайплайн (JWT, EF Core, WebSockets, StaticFiles, Minimal APIs);
/// 4) Полностью удаляет временную БД и временные файлы после завершения прогона.
/// </summary>
public sealed class TestWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _testDbName = $"stankin_test_{Guid.NewGuid():N}"[..28];
    private string _adminConnStr = string.Empty;
    private string _testConnStr = string.Empty;
    private string _uploadsDir = string.Empty;
    private string? _prevDbEnv;
    private string? _prevConnEnv;
    private string? _prevUploadsEnv;
    private string? _prevJwtEnv;

    public string TestDbName => _testDbName;
    public string TestConnectionString => _testConnStr;
    public string RepoRootPath { get; }
    public string WebRootPath { get; }

    public TestWebAppFactory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "StankinMessenger.sln")))
        {
            dir = dir.Parent;
        }
        RepoRootPath = dir?.FullName ?? throw new InvalidOperationException("Не удалось найти корень решения StankinMessenger.sln");
        WebRootPath = Path.Combine(RepoRootPath, "StankinMessengerApi", "wwwroot");
    }

    public async Task InitializeAsync()
    {
        var baseConn = ResolveBaseConnectionString();
        var builder = new NpgsqlConnectionStringBuilder(baseConn);

        var adminBuilder = new NpgsqlConnectionStringBuilder(baseConn)
        {
            Database = "postgres",
            Pooling = false
        };
        _adminConnStr = adminBuilder.ConnectionString;

        builder.Database = _testDbName;
        builder.Pooling = true;
        builder.MinPoolSize = 8;
        builder.MaxPoolSize = 20;
        _testConnStr = builder.ConnectionString;

        _uploadsDir = Path.Combine(Path.GetTempPath(), $"stankin_uploads_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_uploadsDir);

        await using (var conn = new NpgsqlConnection(_adminConnStr))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{_testDbName}\";";
            await cmd.ExecuteNonQueryAsync();
        }

        // Устанавливаем переменные окружения ДО запуска Program.cs, чтобы builder.Configuration
        // использовал изолированную тестовую БД, временную папку uploads и единый JWT-ключ
        _prevDbEnv = Environment.GetEnvironmentVariable("DATABASE_URL");
        _prevConnEnv = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
        _prevUploadsEnv = Environment.GetEnvironmentVariable("Storage__UploadsPath");
        _prevJwtEnv = Environment.GetEnvironmentVariable("Jwt__SecretKey");

        Environment.SetEnvironmentVariable("DATABASE_URL", null);
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _testConnStr);
        Environment.SetEnvironmentVariable("Storage__UploadsPath", _uploadsDir);
        Environment.SetEnvironmentVariable("Jwt__SecretKey", "TestSuite_SuperSecretKey_For_STANKIN_Messenger_2026_Min32Chars!");

        // Принудительный запуск хоста и DbInitializer
        using var client = CreateClient();
        var health = await client.GetAsync("/health");
        health.EnsureSuccessStatusCode();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Logging:LogLevel:Default"] = "Warning",
                ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Warning",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning"
            });
        });
    }

    private string ResolveBaseConnectionString()
    {
        var envConn = Environment.GetEnvironmentVariable("TEST_DB_CONNECTION")
                      ?? Environment.GetEnvironmentVariable("DATABASE_URL");
        if (!string.IsNullOrWhiteSpace(envConn))
        {
            var envCfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = envConn })
                .Build();
            return ConnectionStringHelper.Resolve(envCfg);
        }

        var apiDir = Path.Combine(RepoRootPath, "StankinMessengerApi");
        var cfg = new ConfigurationBuilder()
            .SetBasePath(apiDir)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Local.json", optional: true)
            .Build();

        return ConnectionStringHelper.Resolve(cfg);
    }

    public async Task<AuthSession> LoginAsync(string login, string password, string? role = null)
    {
        using var client = CreateClient();
        var res = await client.PostAsJsonAsync("/api/login", new { login, password, role });
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"Login failed ({res.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        return new AuthSession(
            Token: root.GetProperty("token").GetString()!,
            IdUser: root.GetProperty("idUser").GetInt32(),
            Login: root.GetProperty("login").GetString()!,
            Role: root.GetProperty("role").GetString()!,
            FullName: root.TryGetProperty("fullName", out var fn) ? fn.GetString() : null);
    }

    public HttpClient CreateAuthClient(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task<WebSocket> ConnectWebSocketAsync(string token, CancellationToken ct = default)
    {
        var wsClient = Server.CreateWebSocketClient();
        var uri = new Uri(Server.BaseAddress, $"/ws?access_token={Uri.EscapeDataString(token)}");
        return await wsClient.ConnectAsync(uri, ct);
    }

    public static async Task SendWsJsonAsync(WebSocket ws, object payload, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(payload);
        var bytes = Encoding.UTF8.GetBytes(json);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    public static async Task<JsonDocument> ReceiveWsJsonAsync(WebSocket ws, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var result = await ws.ReceiveAsync(buffer, cts.Token);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException("WebSocket closed unexpectedly.");
            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) break;
        }
        return JsonDocument.Parse(ms.ToArray());
    }

    public static async Task<JsonDocument> ReceiveWsEventOfTypeAsync(WebSocket ws, string expectedType, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;
            var doc = await ReceiveWsJsonAsync(ws, remaining);
            if (doc.RootElement.TryGetProperty("type", out var t) && t.GetString() == expectedType)
                return doc;
            doc.Dispose();
        }
        throw new TimeoutException($"Не получено WebSocket-событие типа '{expectedType}' в пределах таймаута.");
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        Environment.SetEnvironmentVariable("DATABASE_URL", _prevDbEnv);
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", _prevConnEnv);
        Environment.SetEnvironmentVariable("Storage__UploadsPath", _prevUploadsEnv);
        Environment.SetEnvironmentVariable("Jwt__SecretKey", _prevJwtEnv);
        NpgsqlConnection.ClearAllPools();

        if (!string.IsNullOrWhiteSpace(_adminConnStr))
        {
            try
            {
                await using var conn = new NpgsqlConnection(_adminConnStr);
                await conn.OpenAsync();
                await using var term = conn.CreateCommand();
                term.CommandText = $"""
                    SELECT pg_terminate_backend(pid)
                    FROM pg_stat_activity
                    WHERE datname = '{_testDbName}' AND pid <> pg_backend_pid();
                    """;
                await term.ExecuteNonQueryAsync();

                await using var drop = conn.CreateCommand();
                drop.CommandText = $"DROP DATABASE IF EXISTS \"{_testDbName}\";";
                await drop.ExecuteNonQueryAsync();
            }
            catch
            {
                // Игнорируем ошибки очистки при завершении
            }
        }

        if (!string.IsNullOrWhiteSpace(_uploadsDir) && Directory.Exists(_uploadsDir))
        {
            try { Directory.Delete(_uploadsDir, recursive: true); } catch { }
        }
    }
}

[CollectionDefinition("MessengerSuite")]
public sealed class MessengerSuiteCollection : ICollectionFixture<TestWebAppFactory>
{
}
