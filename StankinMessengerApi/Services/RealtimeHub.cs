using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Data;
using StankinMessengerApi.Models;

namespace StankinMessengerApi.Services;

public sealed class WsClientConnection
{
    public string ConnectionId { get; } = Guid.NewGuid().ToString("N");
    public int UserId { get; }
    public string Role { get; }
    public string DisplayName { get; }
    public WebSocket Socket { get; }
    public SemaphoreSlim SendLock { get; } = new(1, 1);
    public int? ActiveCallChatId { get; set; }

    public WsClientConnection(int userId, string role, string displayName, WebSocket socket)
    {
        UserId = userId;
        Role = role;
        DisplayName = displayName;
        Socket = socket;
    }
}

public sealed class CallParticipant
{
    public string ConnectionId { get; init; } = string.Empty;
    public int UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public bool MicOn { get; set; }
    public bool CamOn { get; set; }
    public bool ScreenSharing { get; set; }
}

public sealed class CallAttendanceRecord
{
    public int UserId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public DateTime CheckedInAt { get; init; } = DateTime.UtcNow;
}

public sealed class ActiveCallRoom
{
    public int ChatId { get; init; }
    public string Mode { get; init; } = "video"; // "video" | "audio"
    public int InitiatorUserId { get; init; }
    public string InitiatorName { get; init; } = string.Empty;
    public DateTime StartedAt { get; init; } = DateTime.UtcNow;
    public ConcurrentDictionary<string, CallParticipant> Participants { get; } = new();
    public ConcurrentDictionary<int, CallAttendanceRecord> Attendance { get; } = new();
}

/// <summary>
/// Единый WebSocket-хаб для:
/// 1) мгновенной доставки событий чата (сообщения, правки, удаления, прочтения, реакции, настройки);
/// 2) управления активными аудио-/видеозвонками (инициация — только преподавателем);
/// 3) WebRTC-сигналинга (offer / answer / ICE-кандидаты / состояние камеры и микрофона).
/// </summary>
public class RealtimeHub
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<string, WsClientConnection> _connections = new();
    private readonly ConcurrentDictionary<int, ConcurrentDictionary<string, byte>> _userConnections = new();
    private readonly ConcurrentDictionary<int, ActiveCallRoom> _calls = new();
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RealtimeHub> _logger;

    public RealtimeHub(IServiceScopeFactory scopeFactory, ILogger<RealtimeHub> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    // ========== Управление звонками (REST + WS) ==========

    public ActiveCallRoom? GetCall(int chatId) =>
        _calls.TryGetValue(chatId, out var room) ? room : null;

    public ActiveCallRoom StartOrGetCall(int chatId, string mode, int initiatorUserId, string initiatorName, out bool created)
    {
        var normalizedMode = string.Equals(mode, "audio", StringComparison.OrdinalIgnoreCase) ? "audio" : "video";
        var wasCreated = false;
        var room = _calls.GetOrAdd(chatId, _ =>
        {
            wasCreated = true;
            return new ActiveCallRoom
            {
                ChatId = chatId,
                Mode = normalizedMode,
                InitiatorUserId = initiatorUserId,
                InitiatorName = initiatorName,
                StartedAt = DateTime.UtcNow
            };
        });
        created = wasCreated;
        return room;
    }

    public async Task<bool> EndCallAsync(int chatId, string? reason = null)
    {
        if (!_calls.TryRemove(chatId, out var room)) return false;

        var participants = room.Participants.Values.ToList();
        foreach (var p in participants)
        {
            if (_connections.TryGetValue(p.ConnectionId, out var conn))
            {
                conn.ActiveCallChatId = null;
                await SendToConnectionAsync(conn, new
                {
                    type = "call:ended",
                    chatId,
                    reason = reason ?? "Звонок завершён преподавателем"
                });
            }
        }

        await BroadcastCallStatusAsync(chatId, null);
        return true;
    }

    /// <summary>Завершает все активные звонки, инициированные указанным пользователем (например, при выходе преподавателя).</summary>
    public async Task<int> EndCallsByInitiatorAsync(int initiatorUserId, string? reason = null)
    {
        var chatIds = _calls.Values
            .Where(r => r.InitiatorUserId == initiatorUserId)
            .Select(r => r.ChatId)
            .ToList();

        int endedCount = 0;
        foreach (var chatId in chatIds)
        {
            if (await EndCallAsync(chatId, reason ?? "Преподаватель вышел из приложения"))
                endedCount++;
        }
        return endedCount;
    }

    public bool HasActiveConnection(int userId) =>
        _userConnections.TryGetValue(userId, out var set) && !set.IsEmpty;

    public async Task BroadcastCallStatusAsync(int chatId, ActiveCallRoom? room)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var memberIds = await ChatAccess.GetMemberIdsAsync(db, chatId);

        var payload = room == null
            ? (object)new { type = "call:status", chatId, active = false }
            : new
            {
                type = "call:status",
                chatId,
                active = true,
                mode = room.Mode,
                initiatorId = room.InitiatorUserId,
                initiatorName = room.InitiatorName,
                participantsCount = room.Participants.Count
            };

        await SendToUsersAsync(memberIds, payload);
    }

    // ========== Подключение WebSocket ==========

    public async Task HandleConnectionAsync(WsClientConnection conn, CancellationToken ct)
    {
        _connections[conn.ConnectionId] = conn;
        _userConnections.GetOrAdd(conn.UserId, _ => new ConcurrentDictionary<string, byte>())[conn.ConnectionId] = 0;

        await SendToConnectionAsync(conn, new
        {
            type = "ws:connected",
            connectionId = conn.ConnectionId,
            userId = conn.UserId,
            role = conn.Role
        });

        var buffer = new byte[16 * 1024];
        try
        {
            while (conn.Socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await conn.Socket.ReceiveAsync(buffer, ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await CloseQuietlyAsync(conn.Socket);
                        return;
                    }
                    ms.Write(buffer, 0, result.Count);
                    if (ms.Length > 256 * 1024) // защита от слишком больших пакетов сигналинга
                    {
                        await SendToConnectionAsync(conn, new { type = "error", message = "Слишком большой пакет WebSocket" });
                        return;
                    }
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var text = Encoding.UTF8.GetString(ms.ToArray());
                    await ProcessIncomingMessageAsync(conn, text);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ошибка WebSocket для пользователя {UserId}", conn.UserId);
        }
        finally
        {
            await DisconnectAsync(conn);
        }
    }

    private async Task DisconnectAsync(WsClientConnection conn)
    {
        if (conn.ActiveCallChatId.HasValue)
        {
            await LeaveCallInternalAsync(conn, conn.ActiveCallChatId.Value, endForAll: false);
        }

        _connections.TryRemove(conn.ConnectionId, out _);
        var noMoreConnections = false;
        if (_userConnections.TryGetValue(conn.UserId, out var set))
        {
            set.TryRemove(conn.ConnectionId, out _);
            if (set.IsEmpty)
            {
                _userConnections.TryRemove(conn.UserId, out _);
                noMoreConnections = true;
            }
        }
        await CloseQuietlyAsync(conn.Socket);
        conn.SendLock.Dispose();

        // Если преподаватель закрыл все вкладки приложения — после короткой паузы (на случай F5)
        // автоматически завершаем все конференции, которые он инициировал.
        if (noMoreConnections && conn.Role is Roles.Teacher or Roles.Admin)
        {
            var userId = conn.UserId;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3));
                    if (!HasActiveConnection(userId))
                    {
                        await EndCallsByInitiatorAsync(userId, "Преподаватель вышел из приложения");
                    }
                }
                catch { }
            });
        }
    }

    // ========== Обработка входящих команд WebSocket (WebRTC сигналинг и ping) ==========

    private async Task ProcessIncomingMessageAsync(WsClientConnection conn, string rawJson)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(rawJson); }
        catch { return; }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp)) return;
            var msgType = typeProp.GetString();

            switch (msgType)
            {
                case "ping":
                    await SendToConnectionAsync(conn, new { type = "pong", ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
                    break;

                case "call:join":
                    await HandleCallJoinAsync(conn, root);
                    break;

                case "call:leave":
                {
                    var chatId = root.TryGetProperty("chatId", out var cid) && cid.TryGetInt32(out var id)
                        ? id
                        : conn.ActiveCallChatId ?? 0;
                    var endForAll = root.TryGetProperty("endForAll", out var ef) && ef.ValueKind == JsonValueKind.True;
                    if (chatId > 0) await LeaveCallInternalAsync(conn, chatId, endForAll);
                    break;
                }

                case "call:offer":
                case "call:answer":
                case "call:ice":
                    await RelaySignalAsync(conn, msgType, root);
                    break;

                case "call:state":
                    await HandleCallStateAsync(conn, root);
                    break;
            }
        }
    }

    private async Task HandleCallJoinAsync(WsClientConnection conn, JsonElement root)
    {
        if (!root.TryGetProperty("chatId", out var chatIdProp) || !chatIdProp.TryGetInt32(out var chatId))
            return;

        // Проверяем права доступа к чату в БД
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var access = await ChatAccess.GetAsync(db, chatId, conn.UserId, conn.Role);
        if (access == null || !access.CanRead(conn.Role))
        {
            await SendToConnectionAsync(conn, new { type = "call:error", message = "Нет доступа к этому чату." });
            return;
        }

        // Если звонок ещё не активен — инициировать его может ТОЛЬКО преподаватель/администратор
        var room = GetCall(chatId);
        if (room == null)
        {
            if (conn.Role is not (Roles.Teacher or Roles.Admin))
            {
                await SendToConnectionAsync(conn, new
                {
                    type = "call:error",
                    message = "Звонок ещё не начат. Инициировать звонок может только преподаватель."
                });
                return;
            }

            var requestedMode = root.TryGetProperty("mode", out var m) ? m.GetString() ?? "video" : "video";
            room = StartOrGetCall(chatId, requestedMode, conn.UserId, conn.DisplayName, out _);
            await BroadcastCallStatusAsync(chatId, room);
        }

        // Если это соединение было в другом звонке — выходим
        if (conn.ActiveCallChatId.HasValue && conn.ActiveCallChatId.Value != chatId)
        {
            await LeaveCallInternalAsync(conn, conn.ActiveCallChatId.Value, endForAll: false);
        }

        // Если этот же пользователь уже подключён в этом звонке с другой вкладки — заменяем старое соединение,
        // чтобы один человек не отображался двумя плитками одновременно
        var duplicateConns = room.Participants.Values
            .Where(p => p.UserId == conn.UserId && p.ConnectionId != conn.ConnectionId)
            .Select(p => p.ConnectionId)
            .ToList();
        foreach (var dupId in duplicateConns)
        {
            if (room.Participants.TryRemove(dupId, out _))
            {
                if (_connections.TryGetValue(dupId, out var dupConn))
                    dupConn.ActiveCallChatId = null;

                var leftMsg = new { type = "call:peer-left", chatId, connectionId = dupId };
                foreach (var peer in room.Participants.Values)
                {
                    if (_connections.TryGetValue(peer.ConnectionId, out var peerConn))
                        await SendToConnectionAsync(peerConn, leftMsg);
                }
            }
        }

        var micOn = root.TryGetProperty("micOn", out var mic) && mic.ValueKind == JsonValueKind.True;
        var camOn = root.TryGetProperty("camOn", out var cam) && cam.ValueKind == JsonValueKind.True;

        var existingPeers = room.Participants.Values
            .Where(p => p.ConnectionId != conn.ConnectionId && p.UserId != conn.UserId)
            .Select(SerializePeer)
            .ToList();

        var me = new CallParticipant
        {
            ConnectionId = conn.ConnectionId,
            UserId = conn.UserId,
            DisplayName = conn.DisplayName,
            Role = conn.Role,
            MicOn = micOn,
            CamOn = camOn,
            ScreenSharing = false
        };

        room.Participants[conn.ConnectionId] = me;
        conn.ActiveCallChatId = chatId;

        // Отправляем вошедшему список текущих участников комнаты
        await SendToConnectionAsync(conn, new
        {
            type = "call:joined",
            chatId,
            mode = room.Mode,
            connectionId = conn.ConnectionId,
            initiatorUserId = room.InitiatorUserId,
            initiatorName = room.InitiatorName,
            startedAt = room.StartedAt,
            peers = existingPeers
        });

        // Уведомляем остальных участников о новом собеседнике
        var joinEvent = new { type = "call:peer-joined", chatId, peer = SerializePeer(me) };
        foreach (var peer in room.Participants.Values)
        {
            if (peer.ConnectionId == conn.ConnectionId) continue;
            if (_connections.TryGetValue(peer.ConnectionId, out var peerConn))
                await SendToConnectionAsync(peerConn, joinEvent);
        }

        await BroadcastCallStatusAsync(chatId, room);
    }

    private async Task RelaySignalAsync(WsClientConnection sender, string signalType, JsonElement root)
    {
        if (!sender.ActiveCallChatId.HasValue) return;
        if (!root.TryGetProperty("targetConnectionId", out var targetProp)) return;
        var targetId = targetProp.GetString();
        if (string.IsNullOrWhiteSpace(targetId)) return;

        var chatId = sender.ActiveCallChatId.Value;
        var room = GetCall(chatId);
        if (room == null || !room.Participants.ContainsKey(targetId)) return;

        if (!_connections.TryGetValue(targetId, out var targetConn)) return;

        // Пересылаем SDP (offer/answer) или ICE-кандидат без изменений
        object? payload = null;
        if (root.TryGetProperty("sdp", out var sdp))
            payload = new { type = signalType, chatId, fromConnectionId = sender.ConnectionId, sdp };
        else if (root.TryGetProperty("candidate", out var candidate))
            payload = new { type = signalType, chatId, fromConnectionId = sender.ConnectionId, candidate };

        if (payload != null)
            await SendToConnectionAsync(targetConn, payload);
    }

    private async Task HandleCallStateAsync(WsClientConnection sender, JsonElement root)
    {
        if (!sender.ActiveCallChatId.HasValue) return;
        var chatId = sender.ActiveCallChatId.Value;
        var room = GetCall(chatId);
        if (room == null || !room.Participants.TryGetValue(sender.ConnectionId, out var me)) return;

        if (root.TryGetProperty("micOn", out var mic)) me.MicOn = mic.ValueKind == JsonValueKind.True;
        if (root.TryGetProperty("camOn", out var cam)) me.CamOn = cam.ValueKind == JsonValueKind.True;
        if (root.TryGetProperty("screenSharing", out var scr)) me.ScreenSharing = scr.ValueKind == JsonValueKind.True;

        var stateMsg = new
        {
            type = "call:peer-state",
            chatId,
            connectionId = sender.ConnectionId,
            micOn = me.MicOn,
            camOn = me.CamOn,
            screenSharing = me.ScreenSharing
        };

        foreach (var peer in room.Participants.Values)
        {
            if (peer.ConnectionId == sender.ConnectionId) continue;
            if (_connections.TryGetValue(peer.ConnectionId, out var peerConn))
                await SendToConnectionAsync(peerConn, stateMsg);
        }
    }

    private async Task LeaveCallInternalAsync(WsClientConnection conn, int chatId, bool endForAll)
    {
        conn.ActiveCallChatId = null;
        var room = GetCall(chatId);
        if (room == null) return;

        // Если преподаватель/инициатор нажал «Завершить для всех»
        if (endForAll && (conn.Role is Roles.Teacher or Roles.Admin || room.InitiatorUserId == conn.UserId))
        {
            await EndCallAsync(chatId, "Преподаватель завершил звонок");
            return;
        }

        if (!room.Participants.TryRemove(conn.ConnectionId, out _)) return;

        var leftMsg = new { type = "call:peer-left", chatId, connectionId = conn.ConnectionId };
        foreach (var peer in room.Participants.Values)
        {
            if (_connections.TryGetValue(peer.ConnectionId, out var peerConn))
                await SendToConnectionAsync(peerConn, leftMsg);
        }

        // Если комната опустела — закрываем звонок
        if (room.Participants.IsEmpty)
        {
            _calls.TryRemove(chatId, out _);
            await BroadcastCallStatusAsync(chatId, null);
        }
        else
        {
            await BroadcastCallStatusAsync(chatId, room);
        }
    }

    private static object SerializePeer(CallParticipant p) => new
    {
        connectionId = p.ConnectionId,
        userId = p.UserId,
        displayName = p.DisplayName,
        role = p.Role,
        micOn = p.MicOn,
        camOn = p.CamOn,
        screenSharing = p.ScreenSharing
    };

    // ========== Рассылка JSON-сообщений ==========

    public async Task SendToUsersAsync(IEnumerable<int> userIds, object payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        var tasks = new List<Task>();

        foreach (var userId in userIds.Distinct())
        {
            if (!_userConnections.TryGetValue(userId, out var connIds)) continue;
            foreach (var connId in connIds.Keys)
            {
                if (_connections.TryGetValue(connId, out var conn))
                    tasks.Add(SendRawAsync(conn, bytes));
            }
        }

        if (tasks.Count > 0) await Task.WhenAll(tasks);
    }

    public Task SendToConnectionAsync(WsClientConnection conn, object payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        return SendRawAsync(conn, bytes);
    }

    private static async Task SendRawAsync(WsClientConnection conn, byte[] utf8Json)
    {
        if (conn.Socket.State != WebSocketState.Open) return;
        try
        {
            await conn.SendLock.WaitAsync();
            try
            {
                if (conn.Socket.State == WebSocketState.Open)
                {
                    await conn.Socket.SendAsync(utf8Json, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
                }
            }
            finally
            {
                conn.SendLock.Release();
            }
        }
        catch { /* соединение уже закрыто */ }
    }

    private static async Task CloseQuietlyAsync(WebSocket socket)
    {
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed", CancellationToken.None);
        }
        catch { }
    }
}
