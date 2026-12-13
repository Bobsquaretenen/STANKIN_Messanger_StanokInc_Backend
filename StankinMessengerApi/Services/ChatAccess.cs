using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Data;
using StankinMessengerApi.Models;

namespace StankinMessengerApi.Services;

/// <summary>Права текущего пользователя в конкретном чате.</summary>
public sealed record ChatAccessInfo(GroupChat Chat, bool IsMember, bool CanModerate, bool CanWrite)
{
    /// <summary>Читать чат могут участники и администратор.</summary>
    public bool CanRead(string role) => IsMember || role == Roles.Admin;
}

public static class ChatAccess
{
    /// <summary>
    /// Модерировать чат (закрывать отправку, добавлять группы, удалять чужие сообщения) могут:
    /// администратор, владелец чата и преподаватели — участники чата.
    /// Писать в закрытый чат («Только для чтения») могут только модераторы.
    /// </summary>
    public static async Task<ChatAccessInfo?> GetAsync(AppDbContext db, int chatId, int userId, string role)
    {
        var chat = await db.GroupChats.FirstOrDefaultAsync(c => c.IdChat == chatId);
        if (chat == null) return null;

        var isMember = await db.ChatMembers.AnyAsync(cm => cm.IdChat == chatId && cm.IdUser == userId);
        var canModerate = role == Roles.Admin || chat.IdOwner == userId || (role == Roles.Teacher && isMember);
        var canWrite = isMember && (chat.IsOpen || canModerate);
        return new ChatAccessInfo(chat, isMember, canModerate, canWrite);
    }

    public static Task<List<int>> GetMemberIdsAsync(AppDbContext db, int chatId) =>
        db.ChatMembers.Where(cm => cm.IdChat == chatId).Select(cm => cm.IdUser).ToListAsync();
}

/// <summary>Рассылка realtime-событий участникам чатов через WebSocket.</summary>
public class ChatNotifier
{
    private readonly AppDbContext _db;
    private readonly RealtimeHub _hub;

    public ChatNotifier(AppDbContext db, RealtimeHub hub)
    {
        _db = db;
        _hub = hub;
    }

    /// <summary>В чате изменились сообщения (новое, правка, удаление, прочтение, реакция).</summary>
    public async Task ChatUpdatedAsync(int chatId, string reason)
    {
        var ids = await ChatAccess.GetMemberIdsAsync(_db, chatId);
        await _hub.SendToUsersAsync(ids, new { type = "chat:updated", chatId, reason });
    }

    /// <summary>Изменился список чатов / их настройки у перечисленных пользователей.</summary>
    public Task ChatListChangedAsync(IEnumerable<int> userIds) =>
        _hub.SendToUsersAsync(userIds, new { type = "chat:list" });

    public async Task ChatListChangedAsync(int chatId, IEnumerable<int>? extraUserIds = null)
    {
        var ids = await ChatAccess.GetMemberIdsAsync(_db, chatId);
        if (extraUserIds != null) ids.AddRange(extraUserIds);
        await _hub.SendToUsersAsync(ids.Distinct(), new { type = "chat:list" });
    }
}
