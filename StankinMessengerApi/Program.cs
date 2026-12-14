using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StankinMessengerApi.Data;
using StankinMessengerApi.Endpoints;
using StankinMessengerApi.Models;
using StankinMessengerApi.Services;

var builder = WebApplication.CreateBuilder(args);

// Опциональный локальный конфиг для персональных паролей разработчика (исключён из Git),
// при этом переменные окружения (Docker/Render/CI/тесты) всегда имеют высший приоритет
builder.Configuration
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

// Поддержка переменной окружения PORT (используется на Render и других облачных хостингах)
var renderPort = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(renderPort))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{renderPort}");
}

// Лимит тела запроса для загрузки файлов до 50 МБ (+ служебные поля формы)
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = Validation.MaxFileSize + 2 * 1024 * 1024;
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = Validation.MaxFileSize + 2 * 1024 * 1024;
});

// PostgreSQL + EF Core (поддерживает и ConnectionStrings:DefaultConnection, и DATABASE_URL)
var dbConnectionString = ConnectionStringHelper.Resolve(builder.Configuration);
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(dbConnectionString));

// JWT-аутентификация
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<FileStorageService>();
builder.Services.AddSingleton<RealtimeHub>();
builder.Services.AddScoped<ChatNotifier>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = jwtOptions.GetSigningKey(),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = AppClaims.Login,
            RoleClaimType = AppClaims.Role
        };

        // Поддержка JWT через query-параметр ?access_token=... для WebSocket (/ws) и медиа (/api/files/...)
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var path = context.HttpContext.Request.Path;
                if (path.StartsWithSegments("/ws") || path.StartsWithSegments("/api/files"))
                {
                    var queryToken = context.Request.Query["access_token"].FirstOrDefault();
                    if (!string.IsNullOrEmpty(queryToken))
                        context.Token = queryToken;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(Roles.Admin));
    options.AddPolicy("StaffOnly", policy => policy.RequireRole(Roles.Admin, Roles.Teacher));
});

var app = builder.Build();

// Поддержка обратного прокси (Render, Nginx) для корректного определения HTTPS/схемы
var forwardedOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedOptions.KnownIPNetworks.Clear();
forwardedOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedOptions);

// Автоматическая инициализация / миграция БД и создание администратора
await DbInitializer.InitializeAsync(app.Services, app.Configuration, app.Logger);

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var ext = Path.GetExtension(ctx.File.Name).ToLowerInvariant();
        if (ext is ".html" or ".js" or ".css")
        {
            ctx.Context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
            ctx.Context.Response.Headers["Pragma"] = "no-cache";
            ctx.Context.Response.Headers["Expires"] = "0";
        }
    }
});

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(30)
});

app.UseAuthentication();
app.UseAuthorization();

// Маршруты API, Healthcheck и WebSocket
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapAuthEndpoints();
app.MapChatEndpoints();
app.MapMessageEndpoints();
app.MapAdminEndpoints();
app.MapWebSocketEndpoints();

app.Run();

public partial class Program { }
