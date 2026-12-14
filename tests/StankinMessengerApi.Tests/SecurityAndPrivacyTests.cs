using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using StankinMessengerApi.Services;
using StankinMessengerApi.Tests.Infrastructure;

namespace StankinMessengerApi.Tests;

/// <summary>
/// Категория 2: Тестирование безопасности и конфиденциальности (JWT, RBAC, IDOR, Path Traversal, XSS, MIME).
/// </summary>
[Collection("MessengerSuite")]
[Trait("Category", "Security")]
public sealed class SecurityAndPrivacyTests
{
    private readonly TestWebAppFactory _factory;

    public SecurityAndPrivacyTests(TestWebAppFactory factory) => _factory = factory;

    [Theory]
    [InlineData("GET", "/api/me")]
    [InlineData("GET", "/api/chats")]
    [InlineData("GET", "/api/admin/stats")]
    [InlineData("GET", "/api/admin/users")]
    [InlineData("GET", "/api/files/1")]
    [InlineData("GET", "/api/study-groups")]
    public async Task UnauthenticatedRequests_MustReturn401(string method, string path)
    {
        using var client = _factory.CreateClient();
        using var req = new HttpRequestMessage(new HttpMethod(method), path);
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task TamperedOrInvalidJwt_MustBeRejectedWith401()
    {
        var student = await _factory.LoginAsync("241801", "student123", "student");
        // Подменяем последний символ подписи JWT
        var parts = student.Token.Split('.');
        Assert.Equal(3, parts.Length);
        var badSig = parts[2][..^1] + (parts[2][^1] == 'A' ? 'B' : 'A');
        var tamperedToken = $"{parts[0]}.{parts[1]}.{badSig}";

        using var badClient = _factory.CreateAuthClient(tamperedToken);
        var res1 = await badClient.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, res1.StatusCode);

        using var garbageClient = _factory.CreateAuthClient("not.a.valid.jwt");
        var res2 = await garbageClient.GetAsync("/api/chats");
        Assert.Equal(HttpStatusCode.Unauthorized, res2.StatusCode);
    }

    [Fact]
    public async Task Rbac_StudentsAndTeachers_CannotAccessPrivilegedEndpoints()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");
        using var tClient = _factory.CreateAuthClient(teacher.Token);
        using var sClient = _factory.CreateAuthClient(student.Token);

        // Студент не имеет доступа к админ-панели и функциям преподавателя
        Assert.Equal(HttpStatusCode.Forbidden, (await sClient.GetAsync("/api/admin/stats")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sClient.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sClient.GetAsync("/api/study-groups")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sClient.PostAsJsonAsync("/api/chats", new { title = "Взлом" })).StatusCode);

        // Преподаватель не имеет доступа к админ-панели
        Assert.Equal(HttpStatusCode.Forbidden, (await tClient.GetAsync("/api/admin/stats")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tClient.PostAsJsonAsync("/api/admin/users", new
        {
            login = "hacked99",
            fullName = "Тест Тестов",
            role = "admin",
            password = "password123"
        })).StatusCode);
    }

    [Fact]
    public async Task CrossChatIdorPrevention_NonMemberCannotReadMessagesOrDownloadFiles()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var outsider = await _factory.LoginAsync("241901", "student123", "student"); // группа ИДБ-24-19
        using var tClient = _factory.CreateAuthClient(teacher.Token);
        using var outsiderClient = _factory.CreateAuthClient(outsider.Token);

        // Чат только для группы ИДБ-24-18 (студент 241901 в него не входит)
        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Приватный чат ИДБ-24-18",
            isOpen = true,
            groupNames = new[] { "ИДБ-24-18" }
        });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        // Загружаем приватный файл в чат
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("Секретный билет экзамена"));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(content, "file", "secret.txt");
        form.Add(new StringContent("file"), "kind");
        var upRes = await tClient.PostAsync($"/api/chats/{chatId}/upload", form);
        var fileUrl = JsonDocument.Parse(await upRes.Content.ReadAsStringAsync()).RootElement.GetProperty("fileUrl").GetString()!;

        // Посторонний студент должен получить 403 на чтение сообщений, отправку, скачивание файла и статус звонка
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/chats/{chatId}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.PostAsJsonAsync("/api/messages", new { idChat = chatId, info = "IDOR!" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync(fileUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/chats/{chatId}/call/status")).StatusCode);

        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }

    [Fact]
    public async Task ReadOnlyChat_BlocksStudentMessagesAndUploads_AllowsTeacher()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");
        using var tClient = _factory.CreateAuthClient(teacher.Token);
        using var sClient = _factory.CreateAuthClient(student.Token);

        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Только чтение",
            isOpen = false,
            groupNames = new[] { "ИДБ-24-18" }
        });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        // Студент не может писать и прикреплять файлы, а также не может инициировать звонок
        Assert.Equal(HttpStatusCode.Forbidden, (await sClient.PostAsJsonAsync("/api/messages", new { idChat = chatId, info = "Пробую писать" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sClient.PostAsJsonAsync($"/api/chats/{chatId}/call/start", new { mode = "video" })).StatusCode);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("test")), "file", "blocked.txt");
        form.Add(new StringContent("file"), "kind");
        Assert.Equal(HttpStatusCode.Forbidden, (await sClient.PostAsync($"/api/chats/{chatId}/upload", form)).StatusCode);

        // Преподаватель может писать в режиме «Только чтение»
        Assert.Equal(HttpStatusCode.OK, (await tClient.PostAsJsonAsync("/api/messages", new { idChat = chatId, info = "Объявление преподавателя" })).StatusCode);

        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }

    [Theory]
    [InlineData("malware.exe")]
    [InlineData("script.ps1")]
    [InlineData("dropper.bat")]
    [InlineData("evil.dll")]
    public async Task DangerousExecutableUploads_MustBeBlocked(string fileName)
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        using var tClient = _factory.CreateAuthClient(teacher.Token);

        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new { title = "Проверка файлов", isOpen = true });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(new byte[] { 0x4D, 0x5A, 0x90, 0x00 }), "file", fileName);
        form.Add(new StringContent("file"), "kind");

        var res = await tClient.PostAsync($"/api/chats/{chatId}/upload", form);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }

    [Fact]
    public async Task PathTraversal_AndSvgInlineXss_AndPasswordHashExposure_Protected()
    {
        // 1. Защита от Path Traversal в FileStorageService
        var storage = _factory.Services.GetRequiredService<FileStorageService>();
        Assert.Null(storage.ResolveFullPath("../../appsettings.json"));
        Assert.Null(storage.ResolveFullPath(@"..\..\Program.cs"));
        Assert.Null(storage.ResolveFullPath("../uploads/../appsettings.Local.json"));

        // 2. Проверка PBKDF2-хэширования паролей и отсутствия утечки passwordHash в API
        var hash = PasswordHasher.Hash("MyStr0ng!Pass");
        Assert.StartsWith("PBKDF2$100000$", hash);
        Assert.True(PasswordHasher.Verify("MyStr0ng!Pass", hash, out var needsRehash));
        Assert.False(needsRehash);
        Assert.False(PasswordHasher.Verify("WrongPass", hash, out _));

        var admin = await _factory.LoginAsync("admin", "admin123", "admin");
        using var aClient = _factory.CreateAuthClient(admin.Token);
        var usersRaw = await (await aClient.GetAsync("/api/admin/users")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", usersRaw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PBKDF2", usersRaw, StringComparison.OrdinalIgnoreCase);

        // 3. SVG-изображение всегда отдаётся как attachment + nosniff (защита от Stored XSS)
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        using var tClient = _factory.CreateAuthClient(teacher.Token);
        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new { title = "SVG Security", isOpen = true });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        using var form = new MultipartFormDataContent();
        var svgContent = new ByteArrayContent(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"));
        svgContent.Headers.ContentType = new MediaTypeHeaderValue("image/svg+xml");
        form.Add(svgContent, "file", "xss.svg");
        form.Add(new StringContent("image"), "kind");

        var up = await tClient.PostAsync($"/api/chats/{chatId}/upload", form);
        Assert.Equal(HttpStatusCode.OK, up.StatusCode);
        var svgUrl = JsonDocument.Parse(await up.Content.ReadAsStringAsync()).RootElement.GetProperty("fileUrl").GetString()!;

        var svgRes = await tClient.GetAsync(svgUrl);
        Assert.Equal(HttpStatusCode.OK, svgRes.StatusCode);
        Assert.Equal("nosniff", svgRes.Headers.GetValues("X-Content-Type-Options").First());
        Assert.Equal("attachment", svgRes.Content.Headers.ContentDisposition?.DispositionType);

        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }
}
