using Npgsql;

namespace StankinMessengerApi.Services;

/// <summary>
/// Поддерживает как стандартную строку подключения ASP.NET Core (ConnectionStrings:DefaultConnection),
/// так и переменную окружения DATABASE_URL формата postgres://user:pass@host:port/db (Render, Neon, Supabase, Railway).
/// </summary>
public static class ConnectionStringHelper
{
    public static string Resolve(IConfiguration config)
    {
        var raw = Environment.GetEnvironmentVariable("DATABASE_URL");
        if (string.IsNullOrWhiteSpace(raw))
            raw = config.GetConnectionString("DefaultConnection");

        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException(
                "Не задана строка подключения к PostgreSQL (ConnectionStrings:DefaultConnection или DATABASE_URL).");

        if (raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return ConvertUriToConnectionString(raw);
        }

        return raw;
    }

    private static string ConvertUriToConnectionString(string uriString)
    {
        var uri = new Uri(uriString);
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty
        };

        // Облачные БД (Render/Neon/Supabase) обычно требуют SSL; локальный хост — без SSL
        if (!uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
            !uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            builder.SslMode = SslMode.Require;
        }

        // Применяем query-параметры URI, если они указаны (например ?sslmode=require)
        if (!string.IsNullOrEmpty(uri.Query))
        {
            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                if (kv.Length == 2 && kv[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase) &&
                    Enum.TryParse<SslMode>(kv[1], ignoreCase: true, out var mode))
                {
                    builder.SslMode = mode;
                }
            }
        }

        return builder.ConnectionString;
    }
}
