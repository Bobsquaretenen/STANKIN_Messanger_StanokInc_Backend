using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Data;
using StankinMessengerApi.Models;
using StankinMessengerApi.Services;

namespace StankinMessengerApi.Endpoints;

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization("AdminOnly");

        // Статистика дашборда
        admin.MapGet("/stats", async (AppDbContext db) =>
        {
            var students = await db.Users.CountAsync(u => u.Role == Roles.Student);
            var teachers = await db.Users.CountAsync(u => u.Role == Roles.Teacher);
            var chats = await db.GroupChats.CountAsync();
            var studyGroups = await db.Users
                .Where(u => u.Role == Roles.Student && u.StudyGroup != null)
                .Select(u => u.StudyGroup!)
                .Distinct()
                .CountAsync();

            return Results.Ok(new
            {
                students,
                teachers,
                groups = chats,
                chats,
                studyGroups
            });
        });

        // Персистентный журнал последних действий (сохраняется в PostgreSQL)
        admin.MapGet("/activity", async (int? limit, AppDbContext db) =>
        {
            var take = Math.Clamp(limit ?? 25, 1, 100);
            var items = await db.AdminActivities
                .OrderByDescending(a => a.CreatedAt)
                .ThenByDescending(a => a.IdActivity)
                .Take(take)
                .Select(a => new
                {
                    id = a.IdActivity,
                    type = a.ActionType,
                    title = a.Title,
                    subtitle = a.Subtitle ?? "",
                    createdAt = a.CreatedAt
                })
                .ToListAsync();

            return Results.Ok(items);
        });

        // Список пользователей (без раскрытия хэшей паролей)
        admin.MapGet("/users", async (string? role, AppDbContext db) =>
        {
            var q = db.Users.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(role)) q = q.Where(u => u.Role == role);

            var list = await q
                .OrderBy(u => u.IdUser)
                .Select(u => new
                {
                    idUser = u.IdUser,
                    login = u.Login,
                    fullName = u.FullName,
                    studyGroup = u.StudyGroup,
                    role = u.Role
                })
                .ToListAsync();

            return Results.Ok(list);
        });

        // Создание пользователя (преподавателя или студента)
        admin.MapPost("/users", async (CreateUserDto dto, ClaimsPrincipal principal, AppDbContext db) =>
        {
            var role = (dto.Role ?? Roles.Student).Trim().ToLowerInvariant();
            if (!Roles.All.Contains(role))
                return Results.BadRequest(new { error = "Некорректная роль пользователя." });

            var login = (dto.Login ?? string.Empty).Trim();
            var fullName = Validation.NormalizeName(dto.FullName);
            var studyGroup = role == Roles.Student ? Validation.NormalizeGroup(dto.StudyGroup) : null;
            if (string.IsNullOrWhiteSpace(studyGroup)) studyGroup = null;

            var loginErr = Validation.CheckLogin(login, role);
            if (loginErr != null) return Results.BadRequest(new { error = loginErr });

            var nameErr = Validation.CheckFullName(fullName, required: role != Roles.Admin);
            if (nameErr != null) return Results.BadRequest(new { error = nameErr });

            if (role == Roles.Student && studyGroup != null)
            {
                var grpErr = Validation.CheckStudyGroup(studyGroup);
                if (grpErr != null) return Results.BadRequest(new { error = grpErr });
            }

            if (await db.Users.AnyAsync(u => u.Login.ToLower() == login.ToLower()))
                return Results.BadRequest(new { error = "Логин уже занят." });

            var rawPassword = string.IsNullOrWhiteSpace(dto.Password)
                ? PasswordHasher.Generate()
                : dto.Password.Trim();

            var passErr = Validation.CheckPassword(rawPassword);
            if (passErr != null) return Results.BadRequest(new { error = passErr });

            var user = new User
            {
                Login = login,
                PasswordHash = PasswordHasher.Hash(rawPassword),
                FullName = string.IsNullOrWhiteSpace(fullName) ? null : fullName,
                StudyGroup = studyGroup,
                Role = role
            };
            db.Users.Add(user);

            var roleLabel = role == Roles.Teacher ? "преподаватель" : role == Roles.Student ? "студент" : "администратор";
            var sub = role == Roles.Student && studyGroup != null
                ? $"{user.DisplayName} ({studyGroup})"
                : $"{user.DisplayName} (логин: {login})";

            await LogActivityAsync(db, principal.GetUserId(), "add", $"Создан {roleLabel}", sub);
            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                idUser = user.IdUser,
                login = user.Login,
                fullName = user.FullName,
                studyGroup = user.StudyGroup,
                role = user.Role
            });
        });

        // Массовый импорт студентов (за один запрос и одну чистую запись в журнале активности)
        admin.MapPost("/users/import", async (BulkImportUsersDto dto, ClaimsPrincipal principal, AppDbContext db) =>
        {
            if (dto.Users == null || dto.Users.Count == 0)
                return Results.BadRequest(new { error = "Список студентов пуст." });

            var existingLogins = (await db.Users.Select(u => u.Login.ToLower()).ToListAsync()).ToHashSet();
            var created = new List<object>();
            var errors = new List<string>();
            var groupsAffected = new HashSet<string>();

            foreach (var item in dto.Users)
            {
                var login = (item.Login ?? string.Empty).Trim();
                var fullName = Validation.NormalizeName(item.FullName);
                var studyGroup = Validation.NormalizeGroup(item.StudyGroup);
                if (string.IsNullOrWhiteSpace(studyGroup)) studyGroup = null;

                var err = Validation.CheckLogin(login, Roles.Student)
                          ?? Validation.CheckFullName(fullName, required: true)
                          ?? (studyGroup != null ? Validation.CheckStudyGroup(studyGroup) : null);

                if (err != null)
                {
                    errors.Add($"Логин «{login}»: {err}");
                    continue;
                }

                if (!existingLogins.Add(login.ToLower()))
                {
                    errors.Add($"Логин «{login}»: уже существует в системе.");
                    continue;
                }

                var rawPassword = string.IsNullOrWhiteSpace(item.Password)
                    ? PasswordHasher.Generate()
                    : item.Password.Trim();

                var user = new User
                {
                    Login = login,
                    PasswordHash = PasswordHasher.Hash(rawPassword),
                    FullName = fullName,
                    StudyGroup = studyGroup,
                    Role = Roles.Student
                };
                db.Users.Add(user);

                if (studyGroup != null) groupsAffected.Add(studyGroup);
                created.Add(new { login, password = rawPassword, fullName, studyGroup });
            }

            if (created.Count > 0)
            {
                var groupSummary = groupsAffected.Count > 0
                    ? $" · группы: {string.Join(", ", groupsAffected.OrderBy(g => g).Take(4))}"
                    : "";
                await LogActivityAsync(db, principal.GetUserId(), "add",
                    "Импорт студентов",
                    $"Добавлено: {created.Count} чел.{groupSummary}");
                await db.SaveChangesAsync();
            }

            return Results.Ok(new
            {
                createdCount = created.Count,
                created,
                errors
            });
        });

        // Редактирование пользователя (ФИО, логин, учебная группа)
        admin.MapPut("/users/{id:int}", async (int id, UpdateUserDto dto, ClaimsPrincipal principal, AppDbContext db) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.IdUser == id);
            if (user == null) return Results.NotFound(new { error = "Пользователь не найден." });

            var login = string.IsNullOrWhiteSpace(dto.Login) ? user.Login : dto.Login.Trim();
            var fullName = dto.FullName == null ? (user.FullName ?? string.Empty) : Validation.NormalizeName(dto.FullName);

            var loginErr = Validation.CheckLogin(login, user.Role);
            if (loginErr != null) return Results.BadRequest(new { error = loginErr });

            var nameErr = Validation.CheckFullName(fullName, required: user.Role != Roles.Admin);
            if (nameErr != null) return Results.BadRequest(new { error = nameErr });

            if (!string.Equals(login, user.Login, StringComparison.OrdinalIgnoreCase) &&
                await db.Users.AnyAsync(u => u.IdUser != id && u.Login.ToLower() == login.ToLower()))
            {
                return Results.BadRequest(new { error = "Такой логин уже занят." });
            }

            string? studyGroup = user.StudyGroup;
            if (user.Role == Roles.Student)
            {
                studyGroup = Validation.NormalizeGroup(dto.StudyGroup);
                var grpErr = Validation.CheckStudyGroup(studyGroup);
                if (grpErr != null) return Results.BadRequest(new { error = grpErr });
            }
            else
            {
                studyGroup = null;
            }

            user.Login = login;
            user.FullName = string.IsNullOrWhiteSpace(fullName) ? null : fullName;
            user.StudyGroup = studyGroup;

            if (!string.IsNullOrWhiteSpace(dto.Password))
            {
                var passErr = Validation.CheckPassword(dto.Password.Trim());
                if (passErr != null) return Results.BadRequest(new { error = passErr });
                user.PasswordHash = PasswordHasher.Hash(dto.Password.Trim());
            }

            var roleLabel = user.Role == Roles.Teacher ? "преподаватель" : "студент";
            await LogActivityAsync(db, principal.GetUserId(), "edit",
                $"Изменён {roleLabel}",
                user.DisplayName + (studyGroup != null ? $" ({studyGroup})" : ""));

            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                idUser = user.IdUser,
                login = user.Login,
                fullName = user.FullName,
                studyGroup = user.StudyGroup,
                role = user.Role
            });
        });

        // Смена / сброс пароля пользователя
        admin.MapPut("/users/{id:int}/password",
            async (int id, ChangePasswordDto dto, ClaimsPrincipal principal, AppDbContext db) =>
            {
                var user = await db.Users.FirstOrDefaultAsync(u => u.IdUser == id);
                if (user == null) return Results.NotFound(new { error = "Пользователь не найден." });

                var newPass = (dto.NewPassword ?? string.Empty).Trim();
                var passErr = Validation.CheckPassword(newPass);
                if (passErr != null) return Results.BadRequest(new { error = passErr });

                user.PasswordHash = PasswordHasher.Hash(newPass);

                var actionTitle = user.Role == Roles.Student ? "Сброшен пароль" : "Изменён пароль";
                var roleLabel = user.Role == Roles.Teacher ? "Преподаватель" : "Студент";
                await LogActivityAsync(db, principal.GetUserId(), "edit", actionTitle, $"{roleLabel}: {user.DisplayName}");

                await db.SaveChangesAsync();
                return Results.Ok(new { updated = true });
            });

        // Удаление пользователя
        admin.MapDelete("/users/{id:int}",
            async (int id, ClaimsPrincipal principal, AppDbContext db, FileStorageService storage, RealtimeHub hub) =>
            {
                if (id == principal.GetUserId())
                    return Results.BadRequest(new { error = "Нельзя удалить текущую учётную запись администратора." });

                var user = await db.Users.FirstOrDefaultAsync(u => u.IdUser == id);
                if (user == null) return Results.NotFound(new { error = "Пользователь не найден." });

                var ownedChatIds = await db.GroupChats
                    .Where(c => c.IdOwner == id)
                    .Select(c => c.IdChat)
                    .ToListAsync();

                foreach (var cid in ownedChatIds)
                    await hub.EndCallAsync(cid, "Чат удалён");

                var filePaths = await db.Messages
                    .Where(m => m.IdUser == id || ownedChatIds.Contains(m.IdChat))
                    .Where(m => m.FilePath != null)
                    .Select(m => m.FilePath!)
                    .ToListAsync();

                var roleLabel = user.Role == Roles.Teacher ? "преподаватель" : user.Role == Roles.Student ? "студент" : "пользователь";
                var displayName = user.DisplayName;

                db.Users.Remove(user);
                await LogActivityAsync(db, principal.GetUserId(), "delete", $"Удалён {roleLabel}", displayName);
                await db.SaveChangesAsync();

                foreach (var path in filePaths) storage.DeleteFile(path);

                return Results.Ok(new { deleted = true });
            });

        // Список учебных групп
        admin.MapGet("/study-groups", async (AppDbContext db) =>
        {
            var groups = await db.Users
                .Where(u => u.Role == Roles.Student && u.StudyGroup != null)
                .GroupBy(u => u.StudyGroup!)
                .Select(g => new { name = g.Key, studentsCount = g.Count() })
                .OrderBy(g => g.name)
                .ToListAsync();
            return Results.Ok(groups);
        });

        // Студенты учебной группы
        admin.MapGet("/study-groups/{name}/students", async (string name, AppDbContext db) =>
        {
            var students = await db.Users
                .Where(u => u.Role == Roles.Student && u.StudyGroup == name)
                .Select(u => new
                {
                    idUser = u.IdUser,
                    login = u.Login,
                    fullName = u.FullName,
                    studyGroup = u.StudyGroup
                })
                .OrderBy(u => u.fullName)
                .ToListAsync();
            return Results.Ok(students);
        });

        // Переименование учебной группы
        admin.MapPut("/study-groups/{name}",
            async (string name, RenameGroupDto dto, ClaimsPrincipal principal, AppDbContext db) =>
            {
                var newName = Validation.NormalizeGroup(dto.NewName);
                var grpErr = Validation.CheckStudyGroup(newName);
                if (grpErr != null) return Results.BadRequest(new { error = grpErr });

                if (string.Equals(name, newName, StringComparison.Ordinal))
                    return Results.Ok(new { renamed = 0, name = newName });

                var students = await db.Users
                    .Where(u => u.Role == Roles.Student && u.StudyGroup == name)
                    .ToListAsync();

                if (students.Count == 0)
                    return Results.NotFound(new { error = "Учебная группа не найдена." });

                foreach (var s in students) s.StudyGroup = newName;

                await LogActivityAsync(db, principal.GetUserId(), "edit", "Переименована группа", $"{name} → {newName}");
                await db.SaveChangesAsync();

                return Results.Ok(new { renamed = students.Count, name = newName });
            });

        // Удаление учебной группы и всех её студентов
        admin.MapDelete("/study-groups/{name}",
            async (string name, ClaimsPrincipal principal, AppDbContext db, FileStorageService storage) =>
            {
                var students = await db.Users
                    .Where(u => u.Role == Roles.Student && u.StudyGroup == name)
                    .ToListAsync();

                if (students.Count == 0)
                    return Results.NotFound(new { error = "Учебная группа не найдена." });

                var studentIds = students.Select(s => s.IdUser).ToList();
                var filePaths = await db.Messages
                    .Where(m => studentIds.Contains(m.IdUser) && m.FilePath != null)
                    .Select(m => m.FilePath!)
                    .ToListAsync();

                db.Users.RemoveRange(students);
                await LogActivityAsync(db, principal.GetUserId(), "delete", "Удалена группа",
                    $"{name} ({students.Count} чел.)");
                await db.SaveChangesAsync();

                foreach (var path in filePaths) storage.DeleteFile(path);

                return Results.Ok(new { deletedStudents = students.Count });
            });
    }

    private static Task LogActivityAsync(AppDbContext db, int actorId, string type, string title, string? subtitle)
    {
        db.AdminActivities.Add(new AdminActivity
        {
            IdActor = actorId > 0 ? actorId : null,
            ActionType = type,
            Title = title.Length > 120 ? title[..120] : title,
            Subtitle = subtitle != null && subtitle.Length > 255 ? subtitle[..255] : subtitle,
            CreatedAt = DateTime.UtcNow
        });
        return Task.CompletedTask;
    }
}
