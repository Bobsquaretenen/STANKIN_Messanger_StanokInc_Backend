using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using StankinMessengerApi.Models;

namespace StankinMessengerApi.Services;

public class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>Секретный ключ подписи HS256 (не короче 32 символов).</summary>
    public string Key { get; set; } = string.Empty;
    public string Issuer { get; set; } = "StankinMessenger";
    public string Audience { get; set; } = "StankinMessengerClient";
    public int LifetimeHours { get; set; } = 12;

    public SymmetricSecurityKey GetSigningKey()
    {
        if (string.IsNullOrWhiteSpace(Key) || Encoding.UTF8.GetByteCount(Key) < 32)
            throw new InvalidOperationException(
                "Параметр Jwt:Key в appsettings.json должен содержать не менее 32 символов.");
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key));
    }
}

/// <summary>Имена claim-ов, которые кладутся в JWT.</summary>
public static class AppClaims
{
    public const string UserId = "sub";
    public const string Login = "name";
    public const string Role = "role";
    public const string FullName = "full_name";
}

public class JwtTokenService
{
    private readonly JwtOptions _options;
    private readonly JsonWebTokenHandler _handler = new();

    public JwtTokenService(IOptions<JwtOptions> options) => _options = options.Value;

    public (string Token, DateTime ExpiresAt) CreateToken(User user)
    {
        var expires = DateTime.UtcNow.AddHours(_options.LifetimeHours);
        var claims = new List<Claim>
        {
            new(AppClaims.UserId, user.IdUser.ToString()),
            new(AppClaims.Login, user.Login),
            new(AppClaims.Role, user.Role),
            new(AppClaims.FullName, user.FullName ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = expires,
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            SigningCredentials = new SigningCredentials(_options.GetSigningKey(), SecurityAlgorithms.HmacSha256)
        };

        return (_handler.CreateToken(descriptor), expires);
    }
}

public static class ClaimsPrincipalExtensions
{
    public static int GetUserId(this ClaimsPrincipal principal)
    {
        var raw = principal.FindFirstValue(AppClaims.UserId)
                  ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out var id) ? id : 0;
    }

    public static string GetRole(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(AppClaims.Role)
        ?? principal.FindFirstValue(ClaimTypes.Role)
        ?? string.Empty;

    public static string GetDisplayName(this ClaimsPrincipal principal)
    {
        var fullName = principal.FindFirstValue(AppClaims.FullName);
        return string.IsNullOrWhiteSpace(fullName)
            ? principal.FindFirstValue(AppClaims.Login) ?? principal.FindFirstValue(ClaimTypes.Name) ?? ""
            : fullName;
    }
}
