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

            return Results.Ok(new { students, teachers, groups = chats, chats, studyGroups });
        });

        // Персистентный журнал последних действий в официальной таблице storage.story
        admin.MapGet("/activity", async (int? limit, AppDbContext db) =>
        {
            var take = Math.Clamp(limit ?? 25, 1, 100);
            var raw = await db.Stories
                .OrderByDescending(s => s.CreatedAt)
                .ThenByDescending(s => s.Id)
                .Take(take)
                .ToListAsync();

            var items = raw.Select(s => new
            {
                id = s.Id,
                type = MapActionToUiType(s.Action),
                action = s.Action,
                title = s.Action,
                subtitle = s.Subject ?? "",
                completed = s.Completed,
                createdAt = s.CreatedAt
            });

            return Results.Ok(items);
        });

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

        admin.MapPost("/users", async (CreateUserDto dto, AppDbContext db) =>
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

            var roleLabel = role == Roles.Teacher ? "Преподаватель" : role == Roles.Student ? "Студент" : "Администратор";
            var sub = role == Roles.Student && studyGroup != null
                ? $"{roleLabel}: {user.DisplayName} ({studyGroup})"
                : $"{roleLabel}: {user.DisplayName} (логин: {login})";

            LogStory(db, "Создание", sub);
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

        admin.MapPost("/users/import", async (BulkImportUsersDto dto, AppDbContext db) =>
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

                db.Users.Add(new User
                {
                    Login = login,
                    PasswordHash = PasswordHasher.Hash(rawPassword),
                    FullName = fullName,
                    StudyGroup = studyGroup,
                    Role = Roles.Student
                });

                if (studyGroup != null) groupsAffected.Add(studyGroup);
                created.Add(new { login, password = rawPassword, fullName, studyGroup });
            }

            if (created.Count > 0)
            {
                var groupSummary = groupsAffected.Count > 0
                    ? $" · группы: {string.Join(", ", groupsAffected.OrderBy(g => g).Take(4))}"
                    : "";
                LogStory(db, "Создание", $"Импорт студентов: {created.Count} чел.{groupSummary}");
                await db.SaveChangesAsync();
            }

            return Results.Ok(new { createdCount = created.Count, created, errors });
        });

        admin.MapPut("/users/{id:int}", async (int id, UpdateUserDto dto, AppDbContext db) =>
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

            var roleLabel = user.Role == Roles.Teacher ? "Преподаватель" : "Студент";
            LogStory(db, "Изменение", $"{roleLabel}: {user.DisplayName}" + (studyGroup != null ? $" ({studyGroup})" : ""));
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

        admin.MapPut("/users/{id:int}/password", async (int id, ChangePasswordDto dto, AppDbContext db) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.IdUser == id);
            if (user == null) return Results.NotFound(new { error = "Пользователь не найден." });

            var newPass = (dto.NewPassword ?? string.Empty).Trim();
            var passErr = Validation.CheckPassword(newPass);
            if (passErr != null) return Results.BadRequest(new { error = passErr });

            user.PasswordHash = PasswordHasher.Hash(newPass);

            var roleLabel = user.Role == Roles.Teacher ? "Преподаватель" : "Студент";
            LogStory(db, "Изменение", $"Пароль ({roleLabel}: {user.DisplayName})");
            await db.SaveChangesAsync();

            return Results.Ok(new { updated = true });
        });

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

                var filesToDelete = await (
                    from m in db.Messages
                    where m.IdUser == id || ownedChatIds.Contains(m.IdChat)
                    join ma in db.MessageAttachments on m.IdMessage equals ma.IdMessage
                    join f in db.Files on ma.IdFile equals f.IdFile
                    select f).Distinct().ToListAsync();

                var roleLabel = user.Role == Roles.Teacher ? "Преподаватель" : user.Role == Roles.Student ? "Студент" : "Пользователь";
                var displayName = user.DisplayName;

                db.Users.Remove(user);
                if (filesToDelete.Count > 0) db.Files.RemoveRange(filesToDelete);
                LogStory(db, "Удаление", $"{roleLabel}: {displayName}");
                await db.SaveChangesAsync();

                foreach (var f in filesToDelete) storage.DeleteFile(f.FilePath);

                return Results.Ok(new { deleted = true });
            });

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

        admin.MapPut("/study-groups/{name}", async (string name, RenameGroupDto dto, AppDbContext db) =>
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

            LogStory(db, "Изменение", $"Группа: {name} → {newName}");
            await db.SaveChangesAsync();

            return Results.Ok(new { renamed = students.Count, name = newName });
        });

        admin.MapDelete("/study-groups/{name}",
            async (string name, AppDbContext db, FileStorageService storage) =>
            {
                var students = await db.Users
                    .Where(u => u.Role == Roles.Student && u.StudyGroup == name)
                    .ToListAsync();

                if (students.Count == 0)
                    return Results.NotFound(new { error = "Учебная группа не найдена." });

                var studentIds = students.Select(s => s.IdUser).ToList();
                var filesToDelete = await (
                    from m in db.Messages
                    where studentIds.Contains(m.IdUser)
                    join ma in db.MessageAttachments on m.IdMessage equals ma.IdMessage
                    join f in db.Files on ma.IdFile equals f.IdFile
                    select f).Distinct().ToListAsync();

                db.Users.RemoveRange(students);
                if (filesToDelete.Count > 0) db.Files.RemoveRange(filesToDelete);
                LogStory(db, "Удаление", $"Группа: {name} ({students.Count} чел.)");
                await db.SaveChangesAsync();

                foreach (var f in filesToDelete) storage.DeleteFile(f.FilePath);

                return Results.Ok(new { deletedStudents = students.Count });
            });
    }

    private static void LogStory(AppDbContext db, string action, string? subject, bool completed = true)
    {
        db.Stories.Add(new StoryEntry
        {
            Action = action,
            Subject = subject,
            Completed = completed,
            CreatedAt = DateTime.UtcNow
        });
    }

    private static string MapActionToUiType(string? action) => (action ?? string.Empty).ToLowerInvariant() switch
    {
        var s when s.Contains("создан") || s.Contains("добав") || s.Contains("импорт") => "add",
        var s when s.Contains("удал") => "delete",
        _ => "edit"
    };
}
