using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StankinMessengerApi.Data;
using StankinMessengerApi.Services;

namespace StankinMessengerApi.Endpoints;

public static class WebSocketEndpoints
{
    public static void MapWebSocketEndpoints(this WebApplication app)
    {
        app.Map("/ws", async (HttpContext ctx, ClaimsPrincipal principal, AppDbContext db, RealtimeHub hub) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "Ожидается WebSocket-подключение." });
                return;
            }

            var userId = principal.GetUserId();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.IdUser == userId);
            if (user == null)
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var conn = new WsClientConnection(user.IdUser, user.Role, user.DisplayName, socket);
            await hub.HandleConnectionAsync(conn, ctx.RequestAborted);
        }).RequireAuthorization();
    }
}
