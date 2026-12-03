using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using InternalConnect.Api.Domain;
using Microsoft.IdentityModel.Tokens;

namespace InternalConnect.Api.Security;

public static class PasswordHasher
{
    public static string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);

    public static bool Verify(string password, string hash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, hash);
        }
        catch (Exception)
        {
            return false;
        }
    }
}

public class TokenService(IConfiguration configuration)
{
    public int AccessMinutes => int.TryParse(configuration["ACCESS_TOKEN_MINUTES"], out var minutes) ? minutes : 20;
    public int RefreshDays => int.TryParse(configuration["REFRESH_TOKEN_DAYS"], out var days) ? days : 14;

    public (string Token, DateTime ExpiresAt) CreateAccessToken(User user, Guid sessionId)
    {
        var secret = RequireSecret();
        var expires = DateTime.UtcNow.AddMinutes(AccessMinutes);
        var claims = new List<Claim>
        {
            new("sub", user.Id.ToString()),
            new("email", user.Email),
            new("name", user.DisplayName),
            new("role", user.Role.ToString()),
            new("sid", sessionId.ToString())
        };
        if (user.MustChangePassword)
            claims.Add(new Claim("mcp", "1"));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var token = new JwtSecurityToken(
            issuer: configuration["JWT_ISSUER"] ?? "InternalConnect",
            audience: configuration["JWT_AUDIENCE"] ?? "InternalConnect",
            claims: claims,
            notBefore: DateTime.UtcNow.AddSeconds(-5),
            expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    public string CreateRefreshToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));

    public string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }

    public string RequireSecret()
    {
        var secret = configuration["JWT_SECRET"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
            throw new InvalidOperationException("JWT_SECRET phải được cấu hình và dài ít nhất 32 ký tự.");
        return secret;
    }
}

public class UrlSigner(TokenService tokens)
{
    public string Sign(Guid fileId, Guid userId, TimeSpan? lifetime = null)
    {
        var exp = DateTimeOffset.UtcNow.Add(lifetime ?? TimeSpan.FromHours(2)).ToUnixTimeSeconds();
        var payload = $"{fileId:N}|{userId:N}|{exp}";
        var sig = SignPayload(payload);
        return $"/api/files/{fileId}/content?uid={userId:N}&exp={exp}&sig={sig}";
    }

    public bool TryValidate(Guid fileId, Guid userId, long exp, string sig)
    {
        if (exp < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return false;
        var payload = $"{fileId:N}|{userId:N}|{exp}";
        var expected = SignPayload(payload);
        var left = Encoding.UTF8.GetBytes(expected);
        var right = Encoding.UTF8.GetBytes(sig ?? "");
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private string SignPayload(string payload)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(tokens.RequireSecret()));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}

public static class ClaimsUser
{
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(value, out var id))
            throw new Common.AppException(401, "UNAUTHORIZED", "Phiên đăng nhập không hợp lệ.");
        return id;
    }

    public static Guid? GetSessionId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue("sid");
        return Guid.TryParse(value, out var id) ? id : null;
    }
}

public static class AuthCookies
{
    public const string Name = "refresh_token";

    public static void Set(HttpResponse response, string token, DateTime expiresUtc, bool secure)
    {
        response.Cookies.Append(Name, token, Options(expiresUtc, secure));
    }

    public static void Clear(HttpResponse response, bool secure)
    {
        response.Cookies.Delete(Name, Options(DateTime.UtcNow.AddDays(-1), secure));
    }

    private static CookieOptions Options(DateTime expiresUtc, bool secure) => new()
    {
        HttpOnly = true,
        Secure = secure,
        SameSite = SameSiteMode.Lax,
        Path = "/api/auth",
        Expires = new DateTimeOffset(DateTime.SpecifyKind(expiresUtc, DateTimeKind.Utc))
    };
}
