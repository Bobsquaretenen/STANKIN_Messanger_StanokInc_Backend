using System.Security.Cryptography;
using System.Text;

namespace StankinMessengerApi.Services;

/// <summary>
/// Хэширование паролей по алгоритму PBKDF2-SHA256 (без внешних зависимостей).
/// Формат хранения: PBKDF2$итерации$соль(base64)$хэш(base64).
/// Пароли из старой БД, хранившиеся открытым текстом, принимаются один раз
/// и автоматически перехэшируются при успешном входе.
/// </summary>
public static class PasswordHasher
{
    private const string Prefix = "PBKDF2";
    private const int Iterations = 100_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool IsHashed(string stored) => stored.StartsWith(Prefix + "$", StringComparison.Ordinal);

    /// <param name="needsRehash">true, если пароль хранился в устаревшем (открытом) виде.</param>
    public static bool Verify(string password, string stored, out bool needsRehash)
    {
        needsRehash = false;
        if (string.IsNullOrEmpty(stored)) return false;

        if (!IsHashed(stored))
        {
            // Устаревший формат: пароль в открытом виде
            var ok = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(stored));
            needsRehash = ok;
            return ok;
        }

        var parts = stored.Split('$');
        if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations)) return false;

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            needsRehash = iterations < Iterations;
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Случайный пароль из 8 символов (без похожих символов 0/O, 1/l/I).</summary>
    public static string Generate(int length = 8)
    {
        const string chars = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return RandomNumberGenerator.GetString(chars, length);
    }
}
