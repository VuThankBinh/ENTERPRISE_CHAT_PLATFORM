using InternalConnect.Api.Common;
using InternalConnect.Api.Data;
using InternalConnect.Api.Domain;
using InternalConnect.Api.Security;

namespace InternalConnect.Api.Services;

public record AuthResult(string AccessToken, DateTime AccessExpiresAt, string RefreshToken, DateTime RefreshExpiresAt, User User, bool IsOnline);

public class AuthService(AppDbContext db, TokenService tokens, PresenceService presence, AuditService audit, IConfiguration configuration)
{
    public bool CookieSecure => bool.TryParse(configuration["COOKIE_SECURE"], out var secure) && secure;

    public async Task<AuthResult> LoginAsync(string email, string password, string? userAgent, string? ip, CancellationToken ct)
    {
        var normalized = (email ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized) || string.IsNullOrEmpty(password))
            throw Errors.Bad("INVALID_LOGIN", "Email hoặc mật khẩu không đúng.");
        if (await presence.FailedLoginCountAsync(normalized) >= 8)
            throw new AppException(429, "LOCKED_TEMP", "Bạn đã nhập sai quá nhiều lần. Hãy thử lại sau 15 phút.");

        var user = await db.Users.Include(u => u.Profile).Include(u => u.Settings).Include(u => u.NotificationSettings)
            .FirstOrDefaultAsync(u => u.Email == normalized, ct);
        if (user == null || user.IsDeleted || !PasswordHasher.Verify(password, user.PasswordHash))
        {
            await presence.RegisterFailedLoginAsync(normalized);
            audit.Add(null, "auth.login_failed", "User", null, "Đăng nhập thất bại", ip);
            await db.SaveChangesAsync(ct);
            throw Errors.Bad("INVALID_LOGIN", "Email hoặc mật khẩu không đúng.");
        }
        if (user.IsLocked)
            throw new AppException(403, "LOCKED", "Tài khoản đã bị khóa. Liên hệ quản trị viên.");

        await presence.ClearFailedLoginAsync(normalized);
        var (session, refresh) = CreateSession(user.Id, userAgent, ip);
        db.UserSessions.Add(session);
        audit.Add(user.Id, "auth.login", "User", user.Id.ToString(), null, ip);
        await db.SaveChangesAsync(ct);
        return Issue(user, session, refresh, await presence.IsOnlineAsync(user.Id));
    }

    public async Task<AuthResult> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new AppException(401, "UNAUTHORIZED", "Phiên đăng nhập không còn hiệu lực.");
        var hash = tokens.Hash(refreshToken);
        var session = await db.UserSessions.FirstOrDefaultAsync(s => s.RefreshTokenHash == hash, ct);
        if (session == null || session.RevokedAt != null || session.ExpiresAt < DateTime.UtcNow)
            throw new AppException(401, "UNAUTHORIZED", "Phiên đăng nhập không còn hiệu lực.");

        var user = await db.Users.Include(u => u.Profile).Include(u => u.Settings).Include(u => u.NotificationSettings)
            .FirstOrDefaultAsync(u => u.Id == session.UserId && !u.IsDeleted, ct);
        if (user == null || user.IsLocked)
            throw new AppException(401, "UNAUTHORIZED", "Phiên đăng nhập không còn hiệu lực.");

        var replacement = tokens.CreateRefreshToken();
        session.RefreshTokenHash = tokens.Hash(replacement);
        session.ExpiresAt = DateTime.UtcNow.AddDays(tokens.RefreshDays);
        await db.SaveChangesAsync(ct);
        return Issue(user, session, replacement, await presence.IsOnlineAsync(user.Id));
    }

    public async Task LogoutAsync(Guid userId, Guid? sessionId, string? refreshToken, string? ip, CancellationToken ct)
    {
        UserSession? session = null;
        if (sessionId != null)
            session = await db.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
        if (session == null && !string.IsNullOrWhiteSpace(refreshToken))
            session = await db.UserSessions.FirstOrDefaultAsync(s => s.RefreshTokenHash == tokens.Hash(refreshToken), ct);
        if (session != null)
            session.RevokedAt ??= DateTime.UtcNow;
        audit.Add(userId, "auth.logout", "UserSession", session?.Id.ToString(), null, ip);
        await db.SaveChangesAsync(ct);
    }

    public async Task<AuthResult> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, string? userAgent, string? ip, CancellationToken ct)
    {
        TextRules.EnsurePassword(newPassword);
        var user = await db.Users.Include(u => u.Profile).Include(u => u.Settings).Include(u => u.NotificationSettings)
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct) ?? throw Errors.NotFound("Không tìm thấy tài khoản.");
        if (!PasswordHasher.Verify(currentPassword ?? "", user.PasswordHash))
            throw Errors.Bad("INVALID_PASSWORD", "Mật khẩu hiện tại không đúng.");
        if (currentPassword == newPassword)
            throw Errors.Bad("SAME_PASSWORD", "Mật khẩu mới phải khác mật khẩu hiện tại.");

        user.PasswordHash = PasswordHasher.Hash(newPassword);
        user.MustChangePassword = false;
        var sessions = await db.UserSessions.Where(s => s.UserId == userId && s.RevokedAt == null).ToListAsync(ct);
        foreach (var existing in sessions)
            existing.RevokedAt = DateTime.UtcNow;

        var (session, refresh) = CreateSession(userId, userAgent, ip);
        db.UserSessions.Add(session);
        audit.Add(userId, "auth.password_changed", "User", userId.ToString(), null, ip);
        await db.SaveChangesAsync(ct);
        return Issue(user, session, refresh, await presence.IsOnlineAsync(user.Id));
    }

    public async Task<List<Contracts.SessionDto>> SessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken ct) =>
        await db.UserSessions.AsNoTracking().Where(s => s.UserId == userId).OrderByDescending(s => s.CreatedAt).Take(30)
            .Select(s => new Contracts.SessionDto(s.Id, s.UserAgent, s.IpAddress, s.CreatedAt, s.ExpiresAt, s.Id == currentSessionId, s.RevokedAt != null))
            .ToListAsync(ct);

    public async Task RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        var session = await db.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct)
            ?? throw Errors.NotFound("Không tìm thấy phiên.");
        session.RevokedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private (UserSession Session, string RefreshToken) CreateSession(Guid userId, string? userAgent, string? ip)
    {
        var refresh = tokens.CreateRefreshToken();
        var session = new UserSession
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            RefreshTokenHash = tokens.Hash(refresh),
            UserAgent = TextRules.Trim(userAgent, 512),
            IpAddress = TextRules.Trim(ip, 64),
            ExpiresAt = DateTime.UtcNow.AddDays(tokens.RefreshDays)
        };
        return (session, refresh);
    }

    private AuthResult Issue(User user, UserSession session, string refreshToken, bool online)
    {
        var (access, expires) = tokens.CreateAccessToken(user, session.Id);
        return new AuthResult(access, expires, refreshToken, session.ExpiresAt, user, online);
    }
}
