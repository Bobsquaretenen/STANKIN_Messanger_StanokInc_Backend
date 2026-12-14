using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Data;
using StankinMessengerApi.Models;
using StankinMessengerApi.Services;

namespace StankinMessengerApi.Endpoints;

public static class ChatEndpoints
{
    public static void MapChatEndpoints(this WebApplication app)
    {
        app.MapGet("/api/users/{userId:int}/chats",
            async (int userId, ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub) =>
            {
                var meId = principal.GetUserId();
                var role = principal.GetRole();
                if (userId != meId && role != Roles.Admin) return Results.Forbid();

                return Results.Ok(await LoadUserChatsAsync(userId, db, hub));
            }).RequireAuthorization();

        app.MapGet("/api/chats",
            async (ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub) =>
                Results.Ok(await LoadUserChatsAsync(principal.GetUserId(), db, hub)))
           .RequireAuthorization();

        // Глобальный поиск по чатам, сообщениям и именам вложенных файлов (LEFT JOIN message_attachments + storage.files)
        app.MapGet("/api/chats/search", async (string? q, ClaimsPrincipal principal, AppDbContext db) =>
        {
            var query = (q ?? string.Empty).Trim();
            if (query.Length < 1) return Results.Ok(new { chats = Array.Empty<object>(), messages = Array.Empty<object>() });

            var userId = principal.GetUserId();
            var pattern = $"%{query}%";

            var myChatIds = await db.ChatMembers
                .Where(cm => cm.IdUser == userId)
                .Select(cm => cm.IdChat)
                .ToListAsync();

            var matchingChats = await db.GroupChats
                .Where(c => myChatIds.Contains(c.IdChat) && EF.Functions.ILike(c.Title, pattern))
                .Select(c => new
                {
                    idChat = c.IdChat,
                    title = c.Title,
                    isOpen = c.IsOpenNullable ?? true,
                    membersCount = db.ChatMembers.Count(cm => cm.IdChat == c.IdChat)
                })
                .Take(20)
                .ToListAsync();

            var matchingMessages = await (
                from m in db.Messages
                where myChatIds.Contains(m.IdChat)
                join ma in db.MessageAttachments on m.IdMessage equals ma.IdMessage into maGroup
                from ma in maGroup.DefaultIfEmpty()
                join f in db.Files on ma.IdFile equals f.IdFile into fGroup
                from f in fGroup.DefaultIfEmpty()
                where EF.Functions.ILike(m.Info, pattern) || (f != null && EF.Functions.ILike(f.FileName, pattern))
                orderby m.DispatchTime descending
                select new
                {
                    idMessage = m.IdMessage,
                    idChat = m.IdChat,
                    chatTitle = db.GroupChats.Where(c => c.IdChat == m.IdChat).Select(c => c.Title).FirstOrDefault(),
                    info = m.Info,
                    fileName = f != null ? f.FileName : null,
                    msgType = ma != null ? ma.AttachmentType
                        : (m.Info == "[CALL]" || m.Info == "[AUDIO_CALL]" ? MessageTypes.Call : MessageTypes.Text),
                    dispatchTime = m.DispatchTime,
                    authorName = db.Users.Where(u => u.IdUser == m.IdUser)
                        .Select(u => u.FullName ?? u.Login).FirstOrDefault()
                })
                .Take(30)
                .ToListAsync();

            return Results.Ok(new { chats = matchingChats, messages = matchingMessages });
        }).RequireAuthorization();

        // Учебные группы
        app.MapGet("/api/study-groups", async (ClaimsPrincipal principal, AppDbContext db) =>
        {
            if (!Roles.IsStaff(principal.GetRole())) return Results.Forbid();

            var groups = await db.Users
                .Where(u => u.Role == Roles.Student && u.StudyGroup != null)
                .GroupBy(u => u.StudyGroup!)
                .Select(g => new { name = g.Key, studentsCount = g.Count() })
                .OrderBy(g => g.name)
                .ToListAsync();
            return Results.Ok(groups);
        }).RequireAuthorization();

        app.MapGet("/api/study-groups/{name}/students", async (string name, ClaimsPrincipal principal, AppDbContext db) =>
        {
            if (!Roles.IsStaff(principal.GetRole())) return Results.Forbid();

            var students = await db.Users
                .Where(u => u.Role == Roles.Student && u.StudyGroup == name)
                .Select(u => new
                {
                    idUser = u.IdUser,
                    login = u.Login,
                    fullName = u.FullName
                })
                .OrderBy(u => u.fullName)
                .ToListAsync();
            return Results.Ok(students);
        }).RequireAuthorization();

        // Создание группового чата
        app.MapPost("/api/chats", async (CreateChatDto dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
        {
            if (!Roles.IsStaff(principal.GetRole())) return Results.Forbid();

            var title = (dto.Title ?? string.Empty).Trim();
            if (title.Length < 2 || title.Length > Validation.MaxChatTitleLength)
                return Results.BadRequest(new { error = $"Название чата должно быть от 2 до {Validation.MaxChatTitleLength} символов." });

            var ownerId = principal.GetUserId();
            var chat = new GroupChat
            {
                Title = title,
                IdOwner = ownerId,
                IsOpen = dto.IsOpen
            };
            db.GroupChats.Add(chat);
            await db.SaveChangesAsync();

            var memberIds = new HashSet<int> { ownerId };
            db.ChatMembers.Add(new ChatMember { IdUser = ownerId, IdChat = chat.IdChat });

            var groupNames = dto.GroupNames?.Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().ToList() ?? new();
            int addedStudents = 0;

            if (groupNames.Count > 0)
            {
                var studentIds = await db.Users
                    .Where(u => u.Role == Roles.Student && u.StudyGroup != null && groupNames.Contains(u.StudyGroup!))
                    .Select(u => u.IdUser)
                    .ToListAsync();

                foreach (var id in studentIds)
                {
                    if (memberIds.Add(id))
                    {
                        db.ChatMembers.Add(new ChatMember { IdUser = id, IdChat = chat.IdChat });
                        addedStudents++;
                    }
                }
            }

            await db.SaveChangesAsync();
            await notifier.ChatListChangedAsync(memberIds);

            return Results.Ok(new
            {
                idChat = chat.IdChat,
                title = chat.Title,
                isOpen = chat.IsOpen,
                addedStudents
            });
        }).RequireAuthorization();

        // Обновление чата (название, режим «Только для чтения»)
        app.MapPut("/api/chats/{chatId:int}",
            async (int chatId, UpdateChatDto dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var access = await ChatAccess.GetAsync(db, chatId, principal.GetUserId(), principal.GetRole());
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanModerate) return Results.Forbid();

                if (!string.IsNullOrWhiteSpace(dto.Title))
                {
                    var title = dto.Title.Trim();
                    if (title.Length < 2 || title.Length > Validation.MaxChatTitleLength)
                        return Results.BadRequest(new { error = $"Название чата должно быть от 2 до {Validation.MaxChatTitleLength} символов." });
                    access.Chat.Title = title;
                }

                if (dto.IsOpen.HasValue) access.Chat.IsOpen = dto.IsOpen.Value;

                await db.SaveChangesAsync();
                await notifier.ChatListChangedAsync(chatId);
                await notifier.ChatUpdatedAsync(chatId, "chat_settings");

                return Results.Ok(new
                {
                    idChat = access.Chat.IdChat,
                    title = access.Chat.Title,
                    isOpen = access.Chat.IsOpen
                });
            }).RequireAuthorization();

        // Удаление чата + очистка связанных файлов из storage.files и с диска
        app.MapDelete("/api/chats/{chatId:int}",
            async (int chatId, ClaimsPrincipal principal, AppDbContext db, FileStorageService storage, RealtimeHub hub, ChatNotifier notifier) =>
            {
                var access = await ChatAccess.GetAsync(db, chatId, principal.GetUserId(), principal.GetRole());
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanModerate) return Results.Forbid();

                var memberIds = await ChatAccess.GetMemberIdsAsync(db, chatId);

                var filesToDelete = await (
                    from m in db.Messages
                    where m.IdChat == chatId
                    join ma in db.MessageAttachments on m.IdMessage equals ma.IdMessage
                    join f in db.Files on ma.IdFile equals f.IdFile
                    select f)
                    .Distinct()
                    .ToListAsync();

                await hub.EndCallAsync(chatId, "Чат был удалён");

                db.GroupChats.Remove(access.Chat);
                if (filesToDelete.Count > 0) db.Files.RemoveRange(filesToDelete);
                await db.SaveChangesAsync();

                foreach (var f in filesToDelete) storage.DeleteFile(f.FilePath);
                await notifier.ChatListChangedAsync(memberIds);

                return Results.Ok(new { deleted = true });
            }).RequireAuthorization();

        // Добавление учебных групп в чат
        app.MapPost("/api/chats/{chatId:int}/study-groups",
            async (int chatId, AddGroupsDto dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var access = await ChatAccess.GetAsync(db, chatId, principal.GetUserId(), principal.GetRole());
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanModerate) return Results.Forbid();

                var groupNames = dto.GroupNames?.Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().ToList() ?? new();
                if (groupNames.Count == 0) return Results.Ok(new { added = 0 });

                var studentIds = await db.Users
                    .Where(u => u.Role == Roles.Student && u.StudyGroup != null && groupNames.Contains(u.StudyGroup!))
                    .Select(u => u.IdUser)
                    .ToListAsync();

                var existingIds = (await ChatAccess.GetMemberIdsAsync(db, chatId)).ToHashSet();

                int added = 0;
                foreach (var id in studentIds)
                {
                    if (existingIds.Add(id))
                    {
                        db.ChatMembers.Add(new ChatMember { IdUser = id, IdChat = chatId });
                        added++;
                    }
                }
                await db.SaveChangesAsync();

                if (added > 0) await notifier.ChatListChangedAsync(chatId);
                return Results.Ok(new { added });
            }).RequireAuthorization();

        // Список участников чата
        app.MapGet("/api/chats/{chatId:int}/members",
            async (int chatId, ClaimsPrincipal principal, AppDbContext db) =>
            {
                var access = await ChatAccess.GetAsync(db, chatId, principal.GetUserId(), principal.GetRole());
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanRead(principal.GetRole())) return Results.Forbid();

                var members = await db.ChatMembers
                    .Where(cm => cm.IdChat == chatId)
                    .Join(db.Users, cm => cm.IdUser, u => u.IdUser,
                        (cm, u) => new
                        {
                            idUser = u.IdUser,
                            login = u.Login,
                            fullName = u.FullName,
                            studyGroup = u.StudyGroup,
                            role = u.Role,
                            isOwner = u.IdUser == access.Chat.IdOwner
                        })
                    .OrderBy(m => m.role == Roles.Student ? 1 : 0)
                    .ThenBy(m => m.studyGroup)
                    .ThenBy(m => m.fullName)
                    .ToListAsync();

                return Results.Ok(members);
            }).RequireAuthorization();

        app.MapPost("/api/chats/{chatId:int}/members",
            async (int chatId, AddMemberDto dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var access = await ChatAccess.GetAsync(db, chatId, principal.GetUserId(), principal.GetRole());
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanModerate) return Results.Forbid();

                if (!await db.Users.AnyAsync(u => u.IdUser == dto.IdUser))
                    return Results.NotFound(new { error = "Пользователь не найден." });

                if (!await db.ChatMembers.AnyAsync(cm => cm.IdChat == chatId && cm.IdUser == dto.IdUser))
                {
                    db.ChatMembers.Add(new ChatMember { IdChat = chatId, IdUser = dto.IdUser });
                    await db.SaveChangesAsync();
                    await notifier.ChatListChangedAsync(chatId);
                }
                return Results.Ok(new { ok = true });
            }).RequireAuthorization();

        app.MapDelete("/api/chats/{chatId:int}/members/{userId:int}",
            async (int chatId, int userId, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var access = await ChatAccess.GetAsync(db, chatId, principal.GetUserId(), principal.GetRole());
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanModerate) return Results.Forbid();
                if (userId == access.Chat.IdOwner)
                    return Results.BadRequest(new { error = "Нельзя удалить создателя чата." });

                var cm = await db.ChatMembers.FindAsync(userId, chatId);
                if (cm != null)
                {
                    db.ChatMembers.Remove(cm);
                    await db.SaveChangesAsync();
                    await notifier.ChatListChangedAsync(chatId, new[] { userId });
                }
                return Results.Ok(new { ok = true });
            }).RequireAuthorization();

        // ========== Аудио- и видеозвонки + посещаемость ==========

        app.MapPost("/api/chats/{chatId:int}/call/start",
            async (int chatId, StartCallDto? dto, ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub, ChatNotifier notifier) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                if (!Roles.IsStaff(role))
                    return Results.Json(new { error = "Инициировать звонок может только преподаватель." },
                        statusCode: StatusCodes.Status403Forbidden);

                var access = await ChatAccess.GetAsync(db, chatId, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanModerate) return Results.Forbid();

                var mode = string.Equals(dto?.Mode, "audio", StringComparison.OrdinalIgnoreCase) ? "audio" : "video";
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.IdUser == userId);
                var initiatorName = user?.DisplayName ?? principal.GetDisplayName();

                var room = hub.StartOrGetCall(chatId, mode, userId, initiatorName, out var created);

                if (created)
                {
                    db.Messages.Add(new Message
                    {
                        IdChat = chatId,
                        IdUser = userId,
                        Info = mode == "audio" ? "[AUDIO_CALL]" : "[CALL]",
                        DispatchTime = DateTime.UtcNow
                    });
                    await db.SaveChangesAsync();
                    await notifier.ChatUpdatedAsync(chatId, "call_started");
                }

                await hub.BroadcastCallStatusAsync(chatId, room);

                return Results.Ok(new
                {
                    active = true,
                    created,
                    mode = room.Mode,
                    chatId = room.ChatId,
                    initiatorId = room.InitiatorUserId,
                    initiatorName = room.InitiatorName,
                    participantsCount = room.Participants.Count
                });
            }).RequireAuthorization();

        app.MapPost("/api/chats/{chatId:int}/call/end",
            async (int chatId, ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, chatId, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanModerate) return Results.Forbid();

                var ended = await hub.EndCallAsync(chatId, "Преподаватель завершил звонок");
                return Results.Ok(new { ended });
            }).RequireAuthorization();

        app.MapGet("/api/chats/{chatId:int}/call/status",
            async (int chatId, ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub) =>
            {
                var access = await ChatAccess.GetAsync(db, chatId, principal.GetUserId(), principal.GetRole());
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanRead(principal.GetRole())) return Results.Forbid();

                var room = hub.GetCall(chatId);
                if (room == null) return Results.Ok(new { active = false });

                return Results.Ok(new
                {
                    active = true,
                    mode = room.Mode,
                    initiatorId = room.InitiatorUserId,
                    initiatorName = room.InitiatorName,
                    startedAt = room.StartedAt,
                    participantsCount = room.Participants.Count
                });
            }).RequireAuthorization();

        app.MapPost("/api/chats/{chatId:int}/call/attendance",
            async (int chatId, ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, chatId, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.IsMember) return Results.Forbid();

                var room = hub.GetCall(chatId);
                if (room == null)
                    return Results.BadRequest(new { error = "Активный звонок не найден." });

                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.IdUser == userId);
                var rec = room.Attendance.GetOrAdd(userId, _ => new CallAttendanceRecord
                {
                    UserId = userId,
                    FullName = user?.DisplayName ?? principal.GetDisplayName(),
                    CheckedInAt = DateTime.UtcNow
                });

                var memberIds = await ChatAccess.GetMemberIdsAsync(db, chatId);
                await hub.SendToUsersAsync(memberIds, new
                {
                    type = "call:attendance-updated",
                    chatId,
                    userId = rec.UserId,
                    fullName = rec.FullName,
                    checkedInAt = rec.CheckedInAt
                });

                return Results.Ok(new { checkedIn = true, checkedInAt = rec.CheckedInAt });
            }).RequireAuthorization();

        app.MapGet("/api/chats/{chatId:int}/call/attendance",
            async (int chatId, ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, chatId, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanRead(role)) return Results.Forbid();

                var room = hub.GetCall(chatId);
                var attendanceMap = room?.Attendance ?? new System.Collections.Concurrent.ConcurrentDictionary<int, CallAttendanceRecord>();

                if (!access.CanModerate)
                {
                    var mine = attendanceMap.TryGetValue(userId, out var r) ? r : null;
                    return Results.Ok(new { checkedIn = mine != null, checkedInAt = mine?.CheckedInAt });
                }

                var students = await db.ChatMembers
                    .Where(cm => cm.IdChat == chatId)
                    .Join(db.Users, cm => cm.IdUser, u => u.IdUser, (cm, u) => u)
                    .Where(u => u.Role == Roles.Student)
                    .OrderBy(u => u.StudyGroup)
                    .ThenBy(u => u.FullName)
                    .Select(u => new
                    {
                        u.IdUser,
                        FullName = u.FullName ?? u.Login,
                        u.Login,
                        u.StudyGroup
                    })
                    .ToListAsync();

                var list = students.Select(s =>
                {
                    var has = attendanceMap.TryGetValue(s.IdUser, out var rec);
                    return new
                    {
                        idUser = s.IdUser,
                        fullName = s.FullName,
                        login = s.Login,
                        studyGroup = s.StudyGroup,
                        present = has,
                        checkedInAt = has ? rec!.CheckedInAt : (DateTime?)null
                    };
                }).ToList();

                return Results.Ok(new
                {
                    presentCount = list.Count(x => x.present),
                    totalStudents = list.Count,
                    students = list
                });
            }).RequireAuthorization();
    }

    private static async Task<List<object>> LoadUserChatsAsync(int userId, AppDbContext db, RealtimeHub hub)
    {
        var chatIds = await db.ChatMembers
            .Where(cm => cm.IdUser == userId)
            .Select(cm => cm.IdChat)
            .ToListAsync();

        if (chatIds.Count == 0) return new List<object>();

        var chats = await db.GroupChats
            .Where(c => chatIds.Contains(c.IdChat))
            .Select(c => new
            {
                c.IdChat,
                c.Title,
                c.IdOwner,
                IsOpen = c.IsOpenNullable ?? true,
                MembersCount = db.ChatMembers.Count(cm => cm.IdChat == c.IdChat),
                LastMsg = (
                    from m in db.Messages
                    where m.IdChat == c.IdChat
                    orderby m.DispatchTime descending, m.IdMessage descending
                    join ma in db.MessageAttachments on m.IdMessage equals ma.IdMessage into maGroup
                    from ma in maGroup.DefaultIfEmpty()
                    join f in db.Files on ma.IdFile equals f.IdFile into fGroup
                    from f in fGroup.DefaultIfEmpty()
                    select new
                    {
                        m.Info,
                        m.DispatchTime,
                        AttachmentType = ma != null ? ma.AttachmentType : null,
                        FileName = f != null ? f.FileName : null
                    }).FirstOrDefault(),
                UnreadCount = db.Messages
                    .Count(m => m.IdChat == c.IdChat &&
                                m.IdUser != userId &&
                                !db.MessageReads.Any(r => r.IdMessage == m.IdMessage && r.IdUser == userId))
            })
            .ToListAsync();

        return chats
            .OrderByDescending(c => c.LastMsg?.DispatchTime ?? DateTime.MinValue)
            .ThenByDescending(c => c.IdChat)
            .Select(c =>
            {
                var call = hub.GetCall(c.IdChat);
                string? preview = null;
                if (c.LastMsg != null)
                {
                    preview = c.LastMsg.AttachmentType switch
                    {
                        MessageTypes.Image => "📷 Фото",
                        MessageTypes.Video => "🎬 Видео",
                        MessageTypes.Voice or MessageTypes.Audio => "🎤 Голосовое сообщение",
                        MessageTypes.File => $"📎 {c.LastMsg.FileName ?? "Файл"}",
                        _ => c.LastMsg.Info switch
                        {
                            "[AUDIO_CALL]" => "📞 Голосовой звонок",
                            "[CALL]" => "📹 Видеозвонок",
                            _ => c.LastMsg.Info
                        }
                    };
                }

                return (object)new
                {
                    idChat = c.IdChat,
                    title = c.Title,
                    idOwner = c.IdOwner,
                    isOpen = c.IsOpen,
                    membersCount = c.MembersCount,
                    hasActiveCall = call != null,
                    activeCallMode = call?.Mode,
                    unreadCount = c.UnreadCount,
                    lastMessage = preview,
                    lastMessageTime = c.LastMsg?.DispatchTime
                };
            })
            .ToList();
    }
}
