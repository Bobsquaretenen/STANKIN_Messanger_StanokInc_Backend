using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Data;
using StankinMessengerApi.Models;
using StankinMessengerApi.Services;

namespace StankinMessengerApi.Endpoints;

public static class MessageEndpoints
{
    private static readonly HashSet<string> AllowedEmojis = new()
    {
        "👍", "❤️", "✅", "👀", "🔥", "❓", "👏", "😂"
    };

    public static void MapMessageEndpoints(this WebApplication app)
    {
        // Получение сообщений чата вместе со счётчиком прочтений и реакциями
        app.MapGet("/api/chats/{chatId:int}/messages",
            async (int chatId, ClaimsPrincipal principal, AppDbContext db) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, chatId, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.CanRead(role)) return Results.Forbid();

                var membersCount = await db.ChatMembers.CountAsync(cm => cm.IdChat == chatId);
                var totalRecipients = Math.Max(0, membersCount - 1);

                var messages = await db.Messages
                    .Where(m => m.IdChat == chatId)
                    .OrderBy(m => m.DispatchTime)
                    .ThenBy(m => m.IdMessage)
                    .Select(m => new
                    {
                        m.IdMessage,
                        m.IdChat,
                        m.IdUser,
                        m.DispatchTime,
                        m.EditedAt,
                        m.Info,
                        m.MsgType,
                        m.FileName,
                        m.FileSize,
                        m.MimeType,
                        HasFile = m.FilePath != null,
                        AuthorName = db.Users.Where(u => u.IdUser == m.IdUser)
                            .Select(u => u.FullName ?? u.Login).FirstOrDefault(),
                        AuthorRole = db.Users.Where(u => u.IdUser == m.IdUser)
                            .Select(u => u.Role).FirstOrDefault()
                    })
                    .ToListAsync();

                var msgIds = messages.Select(m => m.IdMessage).ToList();

                // Количество прочитавших по каждому сообщению (исключая самого автора)
                var readCounts = msgIds.Count == 0
                    ? new Dictionary<int, int>()
                    : await db.MessageReads
                        .Where(r => msgIds.Contains(r.IdMessage))
                        .GroupBy(r => r.IdMessage)
                        .Select(g => new { IdMessage = g.Key, Count = g.Count() })
                        .ToDictionaryAsync(x => x.IdMessage, x => x.Count);

                // Все реакции в чате
                var rawReactions = msgIds.Count == 0
                    ? new()
                    : await db.MessageReactions
                        .Where(r => msgIds.Contains(r.IdMessage))
                        .Join(db.Users, r => r.IdUser, u => u.IdUser,
                            (r, u) => new
                            {
                                r.IdMessage,
                                r.IdUser,
                                r.Emoji,
                                Name = u.FullName ?? u.Login
                            })
                        .ToListAsync();

                var reactionsByMsg = rawReactions
                    .GroupBy(r => r.IdMessage)
                    .ToDictionary(
                        g => g.Key,
                        g => g.GroupBy(x => x.Emoji)
                              .Select(eg => new
                              {
                                  emoji = eg.Key,
                                  count = eg.Count(),
                                  reactedByMe = eg.Any(x => x.IdUser == userId),
                                  users = eg.Select(x => x.Name).ToList()
                              })
                              .OrderByDescending(x => x.count)
                              .ToList());

                var result = messages.Select(m => new
                {
                    idMessage = m.IdMessage,
                    idChat = m.IdChat,
                    idUser = m.IdUser,
                    dispatchTime = m.DispatchTime,
                    editedAt = m.EditedAt,
                    info = m.Info,
                    msgType = m.MsgType,
                    fileName = m.FileName,
                    fileSize = m.FileSize,
                    mimeType = m.MimeType,
                    fileUrl = m.HasFile ? $"/api/files/{m.IdMessage}" : null,
                    authorName = m.AuthorName ?? "Пользователь",
                    authorRole = m.AuthorRole ?? Roles.Student,
                    readCount = readCounts.GetValueOrDefault(m.IdMessage, 0),
                    totalRecipients,
                    reactions = reactionsByMsg.TryGetValue(m.IdMessage, out var rx) ? (object)rx : Array.Empty<object>()
                });

                return Results.Ok(result);
            }).RequireAuthorization();

        // Отправка текстового сообщения
        app.MapPost("/api/messages",
            async (SendMessageDto dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, dto.IdChat, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.IsMember) return Results.Forbid();
                if (!access.CanWrite)
                    return Results.Json(new { error = "Отправка сообщений закрыта преподавателем." },
                        statusCode: StatusCodes.Status403Forbidden);

                var text = (dto.Info ?? string.Empty).Trim();
                if (text.Length == 0) return Results.BadRequest(new { error = "Сообщение не может быть пустым." });
                if (text.Length > Validation.MaxMessageLength)
                    return Results.BadRequest(new { error = $"Максимальная длина сообщения — {Validation.MaxMessageLength} символов." });

                var msg = new Message
                {
                    IdChat = dto.IdChat,
                    IdUser = userId,
                    Info = text,
                    MsgType = MessageTypes.Text,
                    DispatchTime = DateTime.UtcNow
                };
                db.Messages.Add(msg);
                await db.SaveChangesAsync();

                await notifier.ChatUpdatedAsync(dto.IdChat, "new_message");
                await notifier.ChatListChangedAsync(dto.IdChat);

                return Results.Ok(new { idMessage = msg.IdMessage });
            }).RequireAuthorization();

        // Загрузка и отправка файла / фото / видео / голосового сообщения (до 50 МБ)
        app.MapPost("/api/chats/{chatId:int}/upload",
            async (int chatId, HttpRequest request, ClaimsPrincipal principal, AppDbContext db,
                   FileStorageService storage, ChatNotifier notifier) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, chatId, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.IsMember) return Results.Forbid();
                if (!access.CanWrite)
                    return Results.Json(new { error = "Отправка сообщений закрыта преподавателем." },
                        statusCode: StatusCodes.Status403Forbidden);

                if (!request.HasFormContentType)
                    return Results.BadRequest(new { error = "Ожидается multipart/form-data." });

                var form = await request.ReadFormAsync();
                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
                if (file == null) return Results.BadRequest(new { error = "Файл не передан." });

                var kind = form["kind"].FirstOrDefault();
                var caption = (form["caption"].FirstOrDefault() ?? string.Empty).Trim();
                if (caption.Length > Validation.MaxMessageLength)
                    return Results.BadRequest(new { error = "Подпись слишком длинная." });

                var (stored, error) = await storage.SaveAsync(chatId, file, kind);
                if (error != null || stored == null)
                    return Results.BadRequest(new { error = error ?? "Ошибка загрузки файла." });

                var msg = new Message
                {
                    IdChat = chatId,
                    IdUser = userId,
                    Info = caption,
                    MsgType = stored.MsgType,
                    FileName = stored.FileName,
                    FilePath = stored.RelativePath,
                    FileSize = stored.FileSize,
                    MimeType = stored.MimeType,
                    DispatchTime = DateTime.UtcNow
                };
                db.Messages.Add(msg);
                await db.SaveChangesAsync();

                await notifier.ChatUpdatedAsync(chatId, "new_message");
                await notifier.ChatListChangedAsync(chatId);

                return Results.Ok(new
                {
                    idMessage = msg.IdMessage,
                    msgType = msg.MsgType,
                    fileName = msg.FileName,
                    fileSize = msg.FileSize,
                    mimeType = msg.MimeType,
                    fileUrl = $"/api/files/{msg.IdMessage}"
                });
            })
            .RequireAuthorization()
            .DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(Validation.MaxFileSize + 2 * 1024 * 1024));

        // Скачивание / воспроизведение вложения с проверкой JWT и доступа к чату
        app.MapGet("/api/files/{messageId:int}",
            async (int messageId, bool? download, HttpContext ctx, ClaimsPrincipal principal,
                   AppDbContext db, FileStorageService storage) =>
            {
                var msg = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.IdMessage == messageId);
                if (msg == null || string.IsNullOrEmpty(msg.FilePath))
                    return Results.NotFound(new { error = "Файл не найден." });

                var access = await ChatAccess.GetAsync(db, msg.IdChat, principal.GetUserId(), principal.GetRole());
                if (access == null || !access.CanRead(principal.GetRole()))
                    return Results.Forbid();

                var fullPath = storage.ResolveFullPath(msg.FilePath);
                if (fullPath == null) return Results.NotFound(new { error = "Файл отсутствует на диске." });

                ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                var mime = string.IsNullOrWhiteSpace(msg.MimeType) ? "application/octet-stream" : msg.MimeType;

                var forceDownload = download == true ||
                                    msg.MsgType == MessageTypes.File ||
                                    mime.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase);

                return forceDownload
                    ? Results.File(fullPath, mime, fileDownloadName: msg.FileName ?? "file", enableRangeProcessing: true)
                    : Results.File(fullPath, mime, enableRangeProcessing: true);
            }).RequireAuthorization();

        // Редактирование собственного сообщения
        app.MapPut("/api/messages/{messageId:int}",
            async (int messageId, EditMessageDto dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var msg = await db.Messages.FirstOrDefaultAsync(m => m.IdMessage == messageId);
                if (msg == null) return Results.NotFound(new { error = "Сообщение не найдено." });
                if (msg.IdUser != principal.GetUserId()) return Results.Forbid();
                if (msg.MsgType == MessageTypes.Call)
                    return Results.BadRequest(new { error = "Нельзя редактировать уведомление о звонке." });

                var text = (dto.Info ?? string.Empty).Trim();
                if (msg.MsgType == MessageTypes.Text && text.Length == 0)
                    return Results.BadRequest(new { error = "Текст сообщения не может быть пустым." });
                if (text.Length > Validation.MaxMessageLength)
                    return Results.BadRequest(new { error = "Сообщение слишком длинное." });

                msg.Info = text;
                msg.EditedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();

                await notifier.ChatUpdatedAsync(msg.IdChat, "edited");
                await notifier.ChatListChangedAsync(msg.IdChat);

                return Results.Ok(new { idMessage = msg.IdMessage, info = msg.Info, editedAt = msg.EditedAt });
            }).RequireAuthorization();

        // Удаление сообщения (своё или любое для преподавателя/админа)
        app.MapDelete("/api/messages/{messageId:int}",
            async (int messageId, ClaimsPrincipal principal, AppDbContext db,
                   FileStorageService storage, ChatNotifier notifier) =>
            {
                var msg = await db.Messages.FirstOrDefaultAsync(m => m.IdMessage == messageId);
                if (msg == null) return Results.NotFound(new { error = "Сообщение не найдено." });

                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, msg.IdChat, userId, role);
                if (access == null) return Results.NotFound();

                if (msg.IdUser != userId && !access.CanModerate) return Results.Forbid();

                var filePath = msg.FilePath;
                var chatId = msg.IdChat;

                db.Messages.Remove(msg);
                await db.SaveChangesAsync();

                if (!string.IsNullOrEmpty(filePath)) storage.DeleteFile(filePath);
                await notifier.ChatUpdatedAsync(chatId, "deleted");
                await notifier.ChatListChangedAsync(chatId);

                return Results.Ok(new { deleted = true });
            }).RequireAuthorization();

        // Отметка сообщений чата как прочитанных текущим пользователем
        app.MapPost("/api/chats/{chatId:int}/read",
            async (int chatId, MarkReadDto? dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, chatId, userId, role);
                if (access == null) return Results.NotFound(new { error = "Чат не найден." });
                if (!access.IsMember) return Results.Ok(new { marked = 0 });

                var q = db.Messages.Where(m => m.IdChat == chatId && m.IdUser != userId);
                if (dto?.MessageIds is { Count: > 0 })
                    q = q.Where(m => dto.MessageIds.Contains(m.IdMessage));
                else if (dto?.LastMessageId is > 0)
                    q = q.Where(m => m.IdMessage <= dto.LastMessageId.Value);

                var unreadIds = await q
                    .Where(m => !db.MessageReads.Any(r => r.IdMessage == m.IdMessage && r.IdUser == userId))
                    .Select(m => m.IdMessage)
                    .ToListAsync();

                if (unreadIds.Count == 0) return Results.Ok(new { marked = 0 });

                var now = DateTime.UtcNow;
                foreach (var mid in unreadIds)
                {
                    db.MessageReads.Add(new MessageRead
                    {
                        IdMessage = mid,
                        IdUser = userId,
                        ReadAt = now
                    });
                }

                try
                {
                    await db.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    // Параллельный запрос уже вставил часть отметок — игнорируем дубликат
                }

                await notifier.ChatUpdatedAsync(chatId, "read");
                return Results.Ok(new { marked = unreadIds.Count });
            }).RequireAuthorization();

        // Подробный отчёт «Кто прочитал / кто не прочитал» по конкретному сообщению
        app.MapGet("/api/messages/{messageId:int}/reads",
            async (int messageId, ClaimsPrincipal principal, AppDbContext db) =>
            {
                var msg = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.IdMessage == messageId);
                if (msg == null) return Results.NotFound(new { error = "Сообщение не найдено." });

                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, msg.IdChat, userId, role);
                if (access == null || !access.CanRead(role)) return Results.Forbid();

                // Просмотр детального списка прочитавших доступен автору сообщения, преподавателю и админу
                if (msg.IdUser != userId && !access.CanModerate) return Results.Forbid();

                var allRecipients = await db.ChatMembers
                    .Where(cm => cm.IdChat == msg.IdChat && cm.IdUser != msg.IdUser)
                    .Join(db.Users, cm => cm.IdUser, u => u.IdUser,
                        (cm, u) => new
                        {
                            u.IdUser,
                            FullName = u.FullName ?? u.Login,
                            u.Login,
                            u.StudyGroup,
                            u.Role
                        })
                    .ToListAsync();

                var reads = await db.MessageReads
                    .Where(r => r.IdMessage == messageId)
                    .ToDictionaryAsync(r => r.IdUser, r => r.ReadAt);

                var readers = allRecipients
                    .Where(u => reads.ContainsKey(u.IdUser))
                    .Select(u => new
                    {
                        idUser = u.IdUser,
                        fullName = u.FullName,
                        login = u.Login,
                        studyGroup = u.StudyGroup,
                        role = u.Role,
                        readAt = reads[u.IdUser]
                    })
                    .OrderByDescending(x => x.readAt)
                    .ToList();

                var unread = allRecipients
                    .Where(u => !reads.ContainsKey(u.IdUser))
                    .Select(u => new
                    {
                        idUser = u.IdUser,
                        fullName = u.FullName,
                        login = u.Login,
                        studyGroup = u.StudyGroup,
                        role = u.Role
                    })
                    .OrderBy(x => x.studyGroup)
                    .ThenBy(x => x.fullName)
                    .ToList();

                return Results.Ok(new
                {
                    idMessage = messageId,
                    readCount = readers.Count,
                    totalRecipients = allRecipients.Count,
                    readers,
                    unread
                });
            }).RequireAuthorization();

        // Переключение реакции (эмодзи) на сообщение
        app.MapPost("/api/messages/{messageId:int}/reactions",
            async (int messageId, ToggleReactionDto dto, ClaimsPrincipal principal, AppDbContext db, ChatNotifier notifier) =>
            {
                var emoji = (dto.Emoji ?? string.Empty).Trim();
                if (!AllowedEmojis.Contains(emoji))
                    return Results.BadRequest(new { error = "Недопустимая реакция." });

                var msg = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.IdMessage == messageId);
                if (msg == null) return Results.NotFound(new { error = "Сообщение не найдено." });

                var userId = principal.GetUserId();
                var role = principal.GetRole();
                var access = await ChatAccess.GetAsync(db, msg.IdChat, userId, role);
                if (access == null || !access.CanRead(role)) return Results.Forbid();

                var existing = await db.MessageReactions.FindAsync(messageId, userId, emoji);
                bool added;
                if (existing != null)
                {
                    db.MessageReactions.Remove(existing);
                    added = false;
                }
                else
                {
                    db.MessageReactions.Add(new MessageReaction
                    {
                        IdMessage = messageId,
                        IdUser = userId,
                        Emoji = emoji,
                        CreatedAt = DateTime.UtcNow
                    });
                    added = true;
                }

                await db.SaveChangesAsync();
                await notifier.ChatUpdatedAsync(msg.IdChat, "reaction");

                return Results.Ok(new { idMessage = messageId, emoji, added });
            }).RequireAuthorization();
    }
}
