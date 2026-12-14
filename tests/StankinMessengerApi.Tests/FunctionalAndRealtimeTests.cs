using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using StankinMessengerApi.Tests.Infrastructure;

namespace StankinMessengerApi.Tests;

/// <summary>
/// Категория 1: Функциональное тестирование и тестирование в реальном времени (WebSocket + WebRTC).
/// </summary>
[Collection("MessengerSuite")]
[Trait("Category", "Functional")]
public sealed class FunctionalAndRealtimeTests
{
    private readonly TestWebAppFactory _factory;

    public FunctionalAndRealtimeTests(TestWebAppFactory factory) => _factory = factory;

    [Fact]
    public async Task Auth_AllThreeRoles_CanLoginAndVerifySession()
    {
        var admin = await _factory.LoginAsync("admin", "admin123", "admin");
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");

        Assert.Equal("admin", admin.Role);
        Assert.Equal("teacher", teacher.Role);
        Assert.Equal("student", student.Role);

        foreach (var session in new[] { admin, teacher, student })
        {
            using var client = _factory.CreateAuthClient(session.Token);
            var me = await client.GetAsync("/api/me");
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            using var doc = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
            Assert.Equal(session.Login, doc.RootElement.GetProperty("login").GetString());
            Assert.Equal(session.Role, doc.RootElement.GetProperty("role").GetString());
        }

        // Вход с неверной выбранной ролью должен отклоняться (401)
        using var anon = _factory.CreateClient();
        var wrongRole = await anon.PostAsJsonAsync("/api/login", new { login = "241801", password = "student123", role = "teacher" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongRole.StatusCode);
    }

    [Fact]
    public async Task ChatAndMessages_FullCrud_ReadReceipts_AndSearch()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");

        using var tClient = _factory.CreateAuthClient(teacher.Token);
        using var sClient = _factory.CreateAuthClient(student.Token);

        // 1. Создание чата преподавателем с учебной группой ИДБ-24-18
        var createRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Тест · Алгоритмы",
            isOpen = true,
            groupNames = new[] { "ИДБ-24-18" }
        });
        Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);
        using var createDoc = JsonDocument.Parse(await createRes.Content.ReadAsStringAsync());
        var chatId = createDoc.RootElement.GetProperty("idChat").GetInt32();
        Assert.True(createDoc.RootElement.GetProperty("addedStudents").GetInt32() >= 1);

        // 2. Отправка текстового сообщения преподавателем
        var msgRes = await tClient.PostAsJsonAsync("/api/messages", new
        {
            idChat = chatId,
            info = "Уникальная фраза для проверки поиска #7712"
        });
        Assert.Equal(HttpStatusCode.OK, msgRes.StatusCode);
        using var msgDoc = JsonDocument.Parse(await msgRes.Content.ReadAsStringAsync());
        var msgId = msgDoc.RootElement.GetProperty("idMessage").GetInt32();

        // 3. Редактирование своего сообщения
        var editRes = await tClient.PutAsJsonAsync($"/api/messages/{msgId}", new
        {
            info = "Отредактированное сообщение #7712"
        });
        Assert.Equal(HttpStatusCode.OK, editRes.StatusCode);

        // 4. Глобальный поиск
        var searchRes = await sClient.GetAsync("/api/chats/search?q=7712");
        Assert.Equal(HttpStatusCode.OK, searchRes.StatusCode);
        using var searchDoc = JsonDocument.Parse(await searchRes.Content.ReadAsStringAsync());
        Assert.True(searchDoc.RootElement.GetProperty("messages").GetArrayLength() >= 1);

        // 5. Отметка прочтения студентом и проверка отчёта «Кто прочитал»
        var readRes = await sClient.PostAsJsonAsync($"/api/chats/{chatId}/read", new { lastMessageId = msgId });
        Assert.Equal(HttpStatusCode.OK, readRes.StatusCode);

        var readsRes = await tClient.GetAsync($"/api/messages/{msgId}/reads");
        Assert.Equal(HttpStatusCode.OK, readsRes.StatusCode);
        using var readsDoc = JsonDocument.Parse(await readsRes.Content.ReadAsStringAsync());
        Assert.Equal(1, readsDoc.RootElement.GetProperty("readCount").GetInt32());
        Assert.Contains(readsDoc.RootElement.GetProperty("readers").EnumerateArray(),
            r => r.GetProperty("login").GetString() == "241801");

        // 6. Удаление сообщения и чата
        var delMsg = await tClient.DeleteAsync($"/api/messages/{msgId}");
        Assert.Equal(HttpStatusCode.OK, delMsg.StatusCode);

        var delChat = await tClient.DeleteAsync($"/api/chats/{chatId}");
        Assert.Equal(HttpStatusCode.OK, delChat.StatusCode);
    }

    [Fact]
    public async Task Reactions_StudentLimit1_TeacherLimit3_EnforcedProperly()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");
        using var tClient = _factory.CreateAuthClient(teacher.Token);
        using var sClient = _factory.CreateAuthClient(student.Token);

        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Тест реакций",
            isOpen = true,
            groupNames = new[] { "ИДБ-24-18" }
        });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        var mRes = await tClient.PostAsJsonAsync("/api/messages", new { idChat = chatId, info = "Проверяем лимиты реакций" });
        var msgId = JsonDocument.Parse(await mRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idMessage").GetInt32();

        // Студент: 1-я реакция 👍, затем 2-я ❤️ должна заменить 👍
        await sClient.PostAsJsonAsync($"/api/messages/{msgId}/reactions", new { emoji = "👍" });
        var sSecond = await sClient.PostAsJsonAsync($"/api/messages/{msgId}/reactions", new { emoji = "❤️" });
        Assert.Equal(HttpStatusCode.OK, sSecond.StatusCode);
        using var sDoc = JsonDocument.Parse(await sSecond.Content.ReadAsStringAsync());
        Assert.Contains("👍", sDoc.RootElement.GetProperty("removedEmojis").EnumerateArray().Select(e => e.GetString()));

        // Преподаватель: ставит 3 реакции (👍, 🔥, 👏) -> все 3 сохраняются; при 4-й (😂) удаляется 1-я (👍)
        await tClient.PostAsJsonAsync($"/api/messages/{msgId}/reactions", new { emoji = "👍" });
        await Task.Delay(15);
        await tClient.PostAsJsonAsync($"/api/messages/{msgId}/reactions", new { emoji = "🔥" });
        await Task.Delay(15);
        await tClient.PostAsJsonAsync($"/api/messages/{msgId}/reactions", new { emoji = "👏" });
        await Task.Delay(15);
        var tFourth = await tClient.PostAsJsonAsync($"/api/messages/{msgId}/reactions", new { emoji = "😂" });
        Assert.Equal(HttpStatusCode.OK, tFourth.StatusCode);
        using var tDoc = JsonDocument.Parse(await tFourth.Content.ReadAsStringAsync());
        Assert.Contains("👍", tDoc.RootElement.GetProperty("removedEmojis").EnumerateArray().Select(e => e.GetString()));

        // Проверяем итоговый набор реакций: у студента ровно 1 (❤️), у преподавателя ровно 3 (🔥, 👏, 😂)
        var listRes = await tClient.GetAsync($"/api/chats/{chatId}/messages");
        using var listDoc = JsonDocument.Parse(await listRes.Content.ReadAsStringAsync());
        var reactions = listDoc.RootElement[0].GetProperty("reactions").EnumerateArray().ToList();
        var totalReactionsCount = reactions.Sum(r => r.GetProperty("count").GetInt32());
        Assert.Equal(4, totalReactionsCount);

        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }

    [Fact]
    public async Task MultimediaUploadAndDownload_ImageVoiceVideoFile_WorksWithNormalizedMimeAndRange()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");
        using var tClient = _factory.CreateAuthClient(teacher.Token);
        using var sClient = _factory.CreateAuthClient(student.Token);

        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Тест вложений",
            isOpen = true,
            groupNames = new[] { "ИДБ-24-18" }
        });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        // 1. Голосовое сообщение с параметризованным MIME (как отправляет Chrome MediaRecorder)
        var voicePayload = new byte[2048];
        Random.Shared.NextBytes(voicePayload);
        using var voiceForm = new MultipartFormDataContent();
        var voiceContent = new ByteArrayContent(voicePayload);
        voiceContent.Headers.ContentType = MediaTypeHeaderValue.Parse("audio/webm;codecs=opus");
        voiceForm.Add(voiceContent, "file", "voice_test.webm");
        voiceForm.Add(new StringContent("voice"), "kind");
        voiceForm.Add(new StringContent("7"), "durationSec");

        var voiceUp = await tClient.PostAsync($"/api/chats/{chatId}/upload", voiceForm);
        Assert.Equal(HttpStatusCode.OK, voiceUp.StatusCode);
        using var voiceDoc = JsonDocument.Parse(await voiceUp.Content.ReadAsStringAsync());
        Assert.Equal("voice", voiceDoc.RootElement.GetProperty("msgType").GetString());
        Assert.Equal("audio/webm", voiceDoc.RootElement.GetProperty("mimeType").GetString());
        Assert.Equal(7, voiceDoc.RootElement.GetProperty("durationSec").GetInt32());
        var voiceUrl = voiceDoc.RootElement.GetProperty("fileUrl").GetString()!;

        // Проверка потоковой отдачи голосового сообщения + HTTP Range (206 Partial Content)
        using var rangeReq = new HttpRequestMessage(HttpMethod.Get, voiceUrl);
        rangeReq.Headers.Range = new RangeHeaderValue(0, 511);
        var voiceRangeRes = await sClient.SendAsync(rangeReq);
        Assert.Equal(HttpStatusCode.PartialContent, voiceRangeRes.StatusCode);
        Assert.Equal("audio/webm", voiceRangeRes.Content.Headers.ContentType?.MediaType);
        Assert.Equal(512, (await voiceRangeRes.Content.ReadAsByteArrayAsync()).Length);

        // 2. Обычный документ (PDF / TXT) — проверка скачивания (?download=1) и Content-Disposition
        var docBytes = Encoding.UTF8.GetBytes("Конспект лекции по алгоритмам СТАНКИН 2026.");
        using var fileForm = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(docBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        fileForm.Add(fileContent, "file", "lecture_notes.txt");
        fileForm.Add(new StringContent("file"), "kind");

        var fileUp = await tClient.PostAsync($"/api/chats/{chatId}/upload", fileForm);
        Assert.Equal(HttpStatusCode.OK, fileUp.StatusCode);
        var fileUrl = JsonDocument.Parse(await fileUp.Content.ReadAsStringAsync()).RootElement.GetProperty("fileUrl").GetString()!;

        var dlRes = await sClient.GetAsync($"{fileUrl}?download=1");
        Assert.Equal(HttpStatusCode.OK, dlRes.StatusCode);
        Assert.Equal("attachment", dlRes.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(docBytes, await dlRes.Content.ReadAsByteArrayAsync());

        // 3. Изображение (PNG)
        var pngBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");
        using var imgForm = new MultipartFormDataContent();
        var imgContent = new ByteArrayContent(pngBytes);
        imgContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        imgForm.Add(imgContent, "file", "pixel.png");
        imgForm.Add(new StringContent("image"), "kind");

        var imgUp = await tClient.PostAsync($"/api/chats/{chatId}/upload", imgForm);
        Assert.Equal(HttpStatusCode.OK, imgUp.StatusCode);
        var imgUrl = JsonDocument.Parse(await imgUp.Content.ReadAsStringAsync()).RootElement.GetProperty("fileUrl").GetString()!;
        var imgGet = await sClient.GetAsync(imgUrl);
        Assert.Equal(HttpStatusCode.OK, imgGet.StatusCode);
        Assert.Equal("image/png", imgGet.Content.Headers.ContentType?.MediaType);

        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }

    [Fact]
    public async Task VideoCall_StartDoesNotAutoSendMessage_AttendanceWorks_AndTeacherLogoutEndsCall()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");
        using var tClient = _factory.CreateAuthClient(teacher.Token);
        using var sClient = _factory.CreateAuthClient(student.Token);

        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Тест видеозвонка",
            isOpen = true,
            groupNames = new[] { "ИДБ-24-18" }
        });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        // Преподаватель начинает видеозвонок
        var startRes = await tClient.PostAsJsonAsync($"/api/chats/{chatId}/call/start", new { mode = "video" });
        Assert.Equal(HttpStatusCode.OK, startRes.StatusCode);
        using var startDoc = JsonDocument.Parse(await startRes.Content.ReadAsStringAsync());
        Assert.True(startDoc.RootElement.GetProperty("active").GetBoolean());
        Assert.Equal("video", startDoc.RootElement.GetProperty("mode").GetString());

        // Требование №1: автоматическое сообщение [CALL] НЕ должно отправляться в чат!
        var msgsRes = await tClient.GetAsync($"/api/chats/{chatId}/messages");
        using var msgsDoc = JsonDocument.Parse(await msgsRes.Content.ReadAsStringAsync());
        Assert.Equal(0, msgsDoc.RootElement.GetArrayLength());

        // Студент отмечается на занятии
        var checkIn = await sClient.PostAsync($"/api/chats/{chatId}/call/attendance", null);
        Assert.Equal(HttpStatusCode.OK, checkIn.StatusCode);

        var attRes = await tClient.GetAsync($"/api/chats/{chatId}/call/attendance");
        Assert.Equal(HttpStatusCode.OK, attRes.StatusCode);
        using var attDoc = JsonDocument.Parse(await attRes.Content.ReadAsStringAsync());
        Assert.Equal(1, attDoc.RootElement.GetProperty("presentCount").GetInt32());

        // Выход преподавателя из приложения автоматически завершает звонок
        var logoutRes = await tClient.PostAsync("/api/logout", null);
        Assert.Equal(HttpStatusCode.OK, logoutRes.StatusCode);
        using var logoutDoc = JsonDocument.Parse(await logoutRes.Content.ReadAsStringAsync());
        Assert.True(logoutDoc.RootElement.GetProperty("endedCalls").GetInt32() >= 1);

        var statusAfter = await sClient.GetAsync($"/api/chats/{chatId}/call/status");
        using var statusDoc = JsonDocument.Parse(await statusAfter.Content.ReadAsStringAsync());
        Assert.False(statusDoc.RootElement.GetProperty("active").GetBoolean());

        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }

    [Fact]
    public async Task RealtimeWebSocket_MessagingBroadcast_AndWebRtcSignalingRelay()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        var student = await _factory.LoginAsync("241801", "student123", "student");
        using var tClient = _factory.CreateAuthClient(teacher.Token);

        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Тест WebSocket/WebRTC",
            isOpen = true,
            groupNames = new[] { "ИДБ-24-18" }
        });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        using var wsTeacher = await _factory.ConnectWebSocketAsync(teacher.Token);
        using var wsStudent = await _factory.ConnectWebSocketAsync(student.Token);

        using var tConnDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsTeacher, "ws:connected");
        using var sConnDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsStudent, "ws:connected");
        var teacherConnId = tConnDoc.RootElement.GetProperty("connectionId").GetString()!;
        var studentConnId = sConnDoc.RootElement.GetProperty("connectionId").GetString()!;

        // 1. Проверка ping -> pong (основа для 3-цветного индикатора качества сети)
        await TestWebAppFactory.SendWsJsonAsync(wsStudent, new { type = "ping" });
        using var pongDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsStudent, "pong");
        Assert.True(pongDoc.RootElement.GetProperty("ts").GetInt64() > 0);

        // 2. Мгновенная доставка события chat:updated студенту при отправке сообщения преподавателем
        await tClient.PostAsJsonAsync("/api/messages", new { idChat = chatId, info = "Привет по WebSocket!" });
        using var updDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsStudent, "chat:updated");
        Assert.Equal(chatId, updDoc.RootElement.GetProperty("chatId").GetInt32());

        // 3. Полный цикл WebRTC-сигналинга: call:start -> call:join -> offer -> answer -> ice -> call:ended
        await tClient.PostAsJsonAsync($"/api/chats/{chatId}/call/start", new { mode = "video" });
        using var stDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsStudent, "call:status");
        Assert.True(stDoc.RootElement.GetProperty("active").GetBoolean());

        await TestWebAppFactory.SendWsJsonAsync(wsTeacher, new { type = "call:join", chatId, mode = "video", micOn = true, camOn = true });
        using var tJoined = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsTeacher, "call:joined");
        Assert.Equal(0, tJoined.RootElement.GetProperty("peers").GetArrayLength());

        await TestWebAppFactory.SendWsJsonAsync(wsStudent, new { type = "call:join", chatId, mode = "video", micOn = true, camOn = false });
        using var sJoined = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsStudent, "call:joined");
        Assert.Equal(1, sJoined.RootElement.GetProperty("peers").GetArrayLength());
        using var peerJoined = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsTeacher, "call:peer-joined");
        Assert.Equal(studentConnId, peerJoined.RootElement.GetProperty("peer").GetProperty("connectionId").GetString());

        // Ретрансляция SDP Offer -> Answer -> ICE Candidate
        await TestWebAppFactory.SendWsJsonAsync(wsStudent, new
        {
            type = "call:offer",
            targetConnectionId = teacherConnId,
            sdp = new { type = "offer", sdp = "v=0\r\no=- 1 1 IN IP4 127.0.0.1\r\n" }
        });
        using var offerDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsTeacher, "call:offer");
        Assert.Equal(studentConnId, offerDoc.RootElement.GetProperty("fromConnectionId").GetString());

        await TestWebAppFactory.SendWsJsonAsync(wsTeacher, new
        {
            type = "call:answer",
            targetConnectionId = studentConnId,
            sdp = new { type = "answer", sdp = "v=0\r\no=- 2 2 IN IP4 127.0.0.1\r\n" }
        });
        using var answerDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsStudent, "call:answer");
        Assert.Equal(teacherConnId, answerDoc.RootElement.GetProperty("fromConnectionId").GetString());

        await TestWebAppFactory.SendWsJsonAsync(wsStudent, new
        {
            type = "call:ice",
            targetConnectionId = teacherConnId,
            candidate = new { candidate = "candidate:1 1 UDP 2122252543 127.0.0.1 54321 typ host", sdpMid = "0", sdpMLineIndex = 0 }
        });
        using var iceDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsTeacher, "call:ice");
        Assert.Equal(studentConnId, iceDoc.RootElement.GetProperty("fromConnectionId").GetString());

        // Завершение звонка рассылает call:ended
        await tClient.PostAsync($"/api/chats/{chatId}/call/end", null);
        using var endedDoc = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(wsStudent, "call:ended");
        Assert.Equal(chatId, endedDoc.RootElement.GetProperty("chatId").GetInt32());

        await wsTeacher.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        await wsStudent.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }

    [Fact]
    public async Task VideoCall_SameUserRejoiningFromSecondTab_IsDeduplicated()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        using var tClient = _factory.CreateAuthClient(teacher.Token);

        var chatRes = await tClient.PostAsJsonAsync("/api/chats", new
        {
            title = "Тест дедупликации звонка",
            isOpen = true,
            groupNames = new[] { "ИДБ-24-18" }
        });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        await tClient.PostAsJsonAsync($"/api/chats/{chatId}/call/start", new { mode = "video" });

        using var ws1 = await _factory.ConnectWebSocketAsync(teacher.Token);
        using var ws2 = await _factory.ConnectWebSocketAsync(teacher.Token);
        using var c1 = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(ws1, "ws:connected");
        using var c2 = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(ws2, "ws:connected");

        await TestWebAppFactory.SendWsJsonAsync(ws1, new { type = "call:join", chatId, mode = "video", micOn = true, camOn = true });
        using var j1 = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(ws1, "call:joined");
        Assert.Equal(0, j1.RootElement.GetProperty("peers").GetArrayLength());

        // Тот же пользователь открывает вторую вкладку звонка — он НЕ должен видеть сам себя в peers
        await TestWebAppFactory.SendWsJsonAsync(ws2, new { type = "call:join", chatId, mode = "video", micOn = true, camOn = true });
        using var j2 = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(ws2, "call:joined");
        Assert.Equal(0, j2.RootElement.GetProperty("peers").GetArrayLength());

        var statusRes = await tClient.GetAsync($"/api/chats/{chatId}/call/status");
        using var stDoc = JsonDocument.Parse(await statusRes.Content.ReadAsStringAsync());
        Assert.Equal(1, stDoc.RootElement.GetProperty("participantsCount").GetInt32());

        await tClient.PostAsync($"/api/chats/{chatId}/call/end", null);
        await ws1.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        await ws2.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        await tClient.DeleteAsync($"/api/chats/{chatId}");
    }
}
