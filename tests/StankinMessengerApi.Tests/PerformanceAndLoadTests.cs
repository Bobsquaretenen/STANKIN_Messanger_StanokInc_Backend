using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using StankinMessengerApi.Tests.Infrastructure;
using Xunit.Abstractions;

namespace StankinMessengerApi.Tests;

/// <summary>
/// Категория 3: Нагрузочное тестирование и тестирование производительности (HTTP burst, DB concurrency, WebSocket RTT).
/// </summary>
[Collection("MessengerSuite")]
[Trait("Category", "Performance")]
public sealed class PerformanceAndLoadTests
{
    private readonly TestWebAppFactory _factory;
    private readonly ITestOutputHelper _output;

    public PerformanceAndLoadTests(TestWebAppFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
    }

    private static (double P50, double P95, double Max, double Avg) ComputeStats(List<double> samples)
    {
        samples.Sort();
        double Percentile(double p) => samples[Math.Clamp((int)Math.Ceiling(p * samples.Count) - 1, 0, samples.Count - 1)];
        return (Percentile(0.50), Percentile(0.95), samples[^1], samples.Average());
    }

    [Fact]
    public async Task ConcurrentApiReads_60ParallelRequests_AllSucceedWithinLatencyBudget()
    {
        var student = await _factory.LoginAsync("241801", "student123", "student");
        using var client = _factory.CreateAuthClient(student.Token);

        const int totalRequests = 60;
        const int maxConcurrency = 12;

        // Прогрев всех соединений пула (concurrency = maxConcurrency) и JIT до начала замера
        await Task.WhenAll(Enumerable.Range(0, maxConcurrency).Select(_ => client.GetAsync("/api/chats")));

        using var gate = new SemaphoreSlim(maxConcurrency);
        var latencies = new double[totalRequests];
        var swTotal = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, totalRequests).Select(async i =>
        {
            await gate.WaitAsync();
            try
            {
                var sw = Stopwatch.StartNew();
                var res = await client.GetAsync("/api/chats");
                sw.Stop();
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                latencies[i] = sw.Elapsed.TotalMilliseconds;
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
        swTotal.Stop();

        var stats = ComputeStats(latencies.ToList());
        var rps = totalRequests / Math.Max(0.001, swTotal.Elapsed.TotalSeconds);
        _output.WriteLine($"[Perf: GET /api/chats x{totalRequests} (concurrency={maxConcurrency})] RPS={rps:F1}, Avg={stats.Avg:F1}ms, P50={stats.P50:F1}ms, P95={stats.P95:F1}ms, Max={stats.Max:F1}ms");

        Assert.True(stats.P95 < 1500, $"P95 latency too high: {stats.P95:F1}ms");
    }

    [Fact]
    public async Task ConcurrentMessageWrites_40MessagesBurst_ZeroErrorsAndAllPersisted()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        using var client = _factory.CreateAuthClient(teacher.Token);

        var chatRes = await client.PostAsJsonAsync("/api/chats", new { title = "Нагрузочный чат", isOpen = true });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        const int msgCount = 40;
        var latencies = new double[msgCount];
        var swTotal = Stopwatch.StartNew();

        var tasks = Enumerable.Range(1, msgCount).Select(async i =>
        {
            var sw = Stopwatch.StartNew();
            var res = await client.PostAsJsonAsync("/api/messages", new { idChat = chatId, info = $"Нагрузочное сообщение #{i}" });
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            latencies[i - 1] = sw.Elapsed.TotalMilliseconds;
        });

        await Task.WhenAll(tasks);
        swTotal.Stop();

        var stats = ComputeStats(latencies.ToList());
        var rps = msgCount / Math.Max(0.001, swTotal.Elapsed.TotalSeconds);
        _output.WriteLine($"[Perf: POST /api/messages x{msgCount}] RPS={rps:F1}, Avg={stats.Avg:F1}ms, P50={stats.P50:F1}ms, P95={stats.P95:F1}ms, Max={stats.Max:F1}ms");

        var listRes = await client.GetAsync($"/api/chats/{chatId}/messages");
        using var doc = JsonDocument.Parse(await listRes.Content.ReadAsStringAsync());
        Assert.Equal(msgCount, doc.RootElement.GetArrayLength());

        await client.DeleteAsync($"/api/chats/{chatId}");
    }

    [Fact]
    public async Task ConcurrentWebSockets_20SimultaneousClients_LowPingPongRtt()
    {
        var student = await _factory.LoginAsync("241801", "student123", "student");
        const int clientsCount = 20;
        var sockets = new List<WebSocket>(clientsCount);
        var rtts = new double[clientsCount];

        try
        {
            var connectTasks = Enumerable.Range(0, clientsCount).Select(_ => _factory.ConnectWebSocketAsync(student.Token));
            sockets.AddRange(await Task.WhenAll(connectTasks));

            // Ждём ws:connected от каждого клиента
            await Task.WhenAll(sockets.Select(ws => TestWebAppFactory.ReceiveWsEventOfTypeAsync(ws, "ws:connected")));

            // Параллельный ping -> pong замер
            var pingTasks = sockets.Select(async (ws, idx) =>
            {
                var sw = Stopwatch.StartNew();
                await TestWebAppFactory.SendWsJsonAsync(ws, new { type = "ping" });
                using var pong = await TestWebAppFactory.ReceiveWsEventOfTypeAsync(ws, "pong");
                sw.Stop();
                rtts[idx] = sw.Elapsed.TotalMilliseconds;
            });

            await Task.WhenAll(pingTasks);
            var stats = ComputeStats(rtts.ToList());
            _output.WriteLine($"[Perf: WebSocket x{clientsCount} ping/pong] Avg={stats.Avg:F1}ms, P50={stats.P50:F1}ms, P95={stats.P95:F1}ms, Max={stats.Max:F1}ms");

            Assert.True(stats.P95 < 500, $"WebSocket P95 RTT too high: {stats.P95:F1}ms");
        }
        finally
        {
            foreach (var ws in sockets)
            {
                try
                {
                    if (ws.State == WebSocketState.Open)
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "test end", CancellationToken.None);
                }
                catch { }
                ws.Dispose();
            }
        }
    }

    [Fact]
    public async Task FileUpload_2MbBinaryThroughput_AndMax50MbPolicyConfigured()
    {
        var teacher = await _factory.LoginAsync("teacher", "teacher123", "teacher");
        using var client = _factory.CreateAuthClient(teacher.Token);

        var chatRes = await client.PostAsJsonAsync("/api/chats", new { title = "Нагрузка файлов", isOpen = true });
        var chatId = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync()).RootElement.GetProperty("idChat").GetInt32();

        var data = new byte[2 * 1024 * 1024]; // 2 МБ
        Random.Shared.NextBytes(data);

        using var form = new MultipartFormDataContent();
        var bin = new ByteArrayContent(data);
        bin.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(bin, "file", "payload_2mb.bin");
        form.Add(new StringContent("file"), "kind");

        var sw = Stopwatch.StartNew();
        var upRes = await client.PostAsync($"/api/chats/{chatId}/upload", form);
        sw.Stop();
        Assert.Equal(HttpStatusCode.OK, upRes.StatusCode);

        var fileUrl = JsonDocument.Parse(await upRes.Content.ReadAsStringAsync()).RootElement.GetProperty("fileUrl").GetString()!;
        var swDl = Stopwatch.StartNew();
        var dlRes = await client.GetAsync($"{fileUrl}?download=1");
        var downloaded = await dlRes.Content.ReadAsByteArrayAsync();
        swDl.Stop();

        Assert.Equal(HttpStatusCode.OK, dlRes.StatusCode);
        Assert.Equal(data.Length, downloaded.Length);
        _output.WriteLine($"[Perf: 2 MB Upload={sw.Elapsed.TotalMilliseconds:F1}ms, Download={swDl.Elapsed.TotalMilliseconds:F1}ms]");

        // Проверка лимита конфигурации 50 МБ
        Assert.Equal(50L * 1024 * 1024, StankinMessengerApi.Services.Validation.MaxFileSize);

        await client.DeleteAsync($"/api/chats/{chatId}");
    }
}
