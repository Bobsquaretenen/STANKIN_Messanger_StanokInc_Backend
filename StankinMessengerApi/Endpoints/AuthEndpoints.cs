using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Data;
using StankinMessengerApi.Models;
using StankinMessengerApi.Services;

namespace StankinMessengerApi.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/login", async (LoginDto dto, AppDbContext db, JwtTokenService jwt) =>
        {
            var login = (dto.Login ?? string.Empty).Trim();
            var password = dto.Password ?? string.Empty;

            if (string.IsNullOrWhiteSpace(login) || string.IsNullOrEmpty(password))
                return Results.BadRequest(new { error = "Введите логин и пароль." });

            var user = await db.Users.FirstOrDefaultAsync(u => u.Login == login);
            if (user == null || !PasswordHasher.Verify(password, user.PasswordHash, out var needsRehash))
                return Results.Json(new { error = "Неверный логин или пароль." }, statusCode: StatusCodes.Status401Unauthorized);

            if (!string.IsNullOrWhiteSpace(dto.Role) &&
                !string.Equals(user.Role, dto.Role.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(
                    new { error = "Учётная запись принадлежит другой роли. Выберите верный раздел входа." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            // Автоматическое обновление старого открытого пароля до PBKDF2-хэша
            if (needsRehash)
            {
                user.PasswordHash = PasswordHasher.Hash(password);
                await db.SaveChangesAsync();
            }

            var (token, expiresAt) = jwt.CreateToken(user);

            return Results.Ok(new
            {
                token,
                expiresAt,
                idUser = user.IdUser,
                login = user.Login,
                fullName = user.FullName,
                studyGroup = user.StudyGroup,
                role = user.Role
            });
        }).AllowAnonymous();

        app.MapGet("/api/me", async (ClaimsPrincipal principal, AppDbContext db) =>
        {
            var userId = principal.GetUserId();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.IdUser == userId);
            if (user == null) return Results.Unauthorized();

            return Results.Ok(new
            {
                idUser = user.IdUser,
                login = user.Login,
                fullName = user.FullName,
                studyGroup = user.StudyGroup,
                role = user.Role
            });
        }).RequireAuthorization();

        app.MapPost("/api/logout", async (ClaimsPrincipal principal, RealtimeHub hub) =>
        {
            var userId = principal.GetUserId();
            var endedCalls = userId > 0
                ? await hub.EndCallsByInitiatorAsync(userId, "Преподаватель вышел из приложения")
                : 0;
            return Results.Ok(new { ok = true, endedCalls });
        }).RequireAuthorization();
    }
}
