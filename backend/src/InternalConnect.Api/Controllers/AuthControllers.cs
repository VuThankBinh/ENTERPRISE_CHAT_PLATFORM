using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Security;
using InternalConnect.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace InternalConnect.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(AuthService auth, AccountService accounts) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("login")]
    public async Task<AuthResponse> Login(LoginRequest request, CancellationToken ct)
    {
        var result = await auth.LoginAsync(request.Email, request.Password, Request.Headers.UserAgent, ClientIp(), ct);
        AuthCookies.Set(Response, result.RefreshToken, result.RefreshExpiresAt, auth.CookieSecure);
        return new AuthResponse(result.AccessToken, result.AccessExpiresAt, accounts.ToMe(result.User, result.IsOnline));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<AuthResponse> Refresh(CancellationToken ct)
    {
        RequireAppHeader();
        var result = await auth.RefreshAsync(Request.Cookies[AuthCookies.Name], ct);
        AuthCookies.Set(Response, result.RefreshToken, result.RefreshExpiresAt, auth.CookieSecure);
        return new AuthResponse(result.AccessToken, result.AccessExpiresAt, accounts.ToMe(result.User, result.IsOnline));
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        RequireAppHeader();
        await auth.LogoutAsync(User.GetUserId(), User.GetSessionId(), Request.Cookies[AuthCookies.Name], ClientIp(), ct);
        AuthCookies.Clear(Response, auth.CookieSecure);
        return NoContent();
    }

    [Authorize]
    [HttpPost("change-password")]
    public async Task<AuthResponse> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        var result = await auth.ChangePasswordAsync(User.GetUserId(), request.CurrentPassword, request.NewPassword, Request.Headers.UserAgent, ClientIp(), ct);
        AuthCookies.Set(Response, result.RefreshToken, result.RefreshExpiresAt, auth.CookieSecure);
        return new AuthResponse(result.AccessToken, result.AccessExpiresAt, accounts.ToMe(result.User, result.IsOnline));
    }

    [Authorize]
    [HttpGet("sessions")]
    public Task<List<SessionDto>> Sessions(CancellationToken ct) => auth.SessionsAsync(User.GetUserId(), User.GetSessionId(), ct);

    [Authorize]
    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        await auth.RevokeSessionAsync(User.GetUserId(), id, ct);
        return NoContent();
    }

    private void RequireAppHeader()
    {
        if (Request.Headers["X-Internal-Connect"] != "1")
            throw Errors.Bad("HEADER", "Thiếu tiêu đề yêu cầu.");
    }

    private string? ClientIp() => HttpContext.Connection.RemoteIpAddress?.ToString();
}

[ApiController]
[Authorize]
[Route("api")]
public class AccountController(AccountService accounts) : ControllerBase
{
    [HttpGet("me")]
    public Task<MeDto> Me(CancellationToken ct) => accounts.MeAsync(User.GetUserId(), ct);

    [HttpPut("me")]
    public Task<MeDto> Update(UpdateProfileRequest request, CancellationToken ct) => accounts.UpdateProfileAsync(User.GetUserId(), request, ct);

    [HttpPut("me/avatar")]
    public Task<MeDto> Avatar(FileIdRequest request, CancellationToken ct) => accounts.SetAvatarAsync(User.GetUserId(), request.FileId, ct);

    [HttpPut("me/settings")]
    public Task<UserSettingsDto> Settings(UpdateUserSettingsRequest request, CancellationToken ct) => accounts.UpdateSettingsAsync(User.GetUserId(), request, ct);

    [HttpPost("me/settings/reset")]
    public Task<UserSettingsDto> ResetSettings(CancellationToken ct) => accounts.ResetSettingsAsync(User.GetUserId(), ct);

    [HttpPut("me/notifications")]
    public Task<NotificationSettingsDto> Notifications(UpdateNotificationSettingsRequest request, CancellationToken ct) =>
        accounts.UpdateNotificationsAsync(User.GetUserId(), request, ct);

    [HttpGet("users/search")]
    public Task<List<UserDto>> Search([FromQuery] string? q, [FromQuery] int limit = 20, CancellationToken ct = default) =>
        accounts.SearchAsync(User.GetUserId(), q, limit, ct);

    [HttpGet("nicknames")]
    public async Task<List<object>> Nicknames(CancellationToken ct) =>
        (await accounts.NicknamesAsync(User.GetUserId(), ct)).Select(n => new { userId = n.TargetUserId, nickname = n.Nickname }).ToList<object>();

    [HttpPut("nicknames/{userId:guid}")]
    public async Task<IActionResult> SetNickname(Guid userId, NicknameUpsertRequest request, CancellationToken ct)
    {
        await accounts.SetNicknameAsync(User.GetUserId(), userId, request.Nickname, ct);
        return NoContent();
    }

    [HttpDelete("nicknames/{userId:guid}")]
    public async Task<IActionResult> DeleteNickname(Guid userId, CancellationToken ct)
    {
        await accounts.DeleteNicknameAsync(User.GetUserId(), userId, ct);
        return NoContent();
    }
}

public record FileIdRequest(Guid FileId);
