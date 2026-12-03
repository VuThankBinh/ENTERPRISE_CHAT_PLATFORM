using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Security;
using InternalConnect.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InternalConnect.Api.Controllers;

[ApiController]
[Route("api")]
public class SystemController(AdminService admin) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("public/branding")]
    public Task<PublicBrandingDto> Branding(CancellationToken ct) => admin.BrandingAsync(ct);

    [Authorize]
    [HttpGet("system/menu")]
    public async Task<List<MenuItemDto>> Menu(CancellationToken ct)
    {
        var items = await admin.MenuAsync(ct);
        var adminUser = User.IsInRole("Admin");
        return items.Where(i => i.IsVisible && (!i.RequiresAdmin || adminUser)).ToList();
    }
}

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin")]
public class AdminController(AdminService admin) : ControllerBase
{
    [HttpGet("stats")]
    public Task<AdminStatsDto> Stats(CancellationToken ct) => admin.StatsAsync(ct);

    [HttpGet("users")]
    public Task<PageDto<AdminUserDto>> Users([FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        admin.UsersAsync(q, page, pageSize, ct);

    [HttpPost("users")]
    public Task<AdminUserDto> Create(CreateUserRequest request, CancellationToken ct) =>
        admin.CreateUserAsync(User.GetUserId(), request, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

    [HttpPut("users/{id:guid}/lock")]
    public async Task<IActionResult> Lock(Guid id, LockUserRequest request, CancellationToken ct)
    {
        await admin.LockAsync(User.GetUserId(), id, request.Locked, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        return NoContent();
    }

    [HttpPut("users/{id:guid}/role")]
    public async Task<IActionResult> Role(Guid id, SetUserRoleRequest request, CancellationToken ct)
    {
        await admin.SetRoleAsync(User.GetUserId(), id, request.Role, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        return NoContent();
    }

    [HttpDelete("users/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await admin.DeleteUserAsync(User.GetUserId(), id, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        return NoContent();
    }

    [HttpGet("groups")]
    public Task<PageDto<AdminGroupDto>> Groups([FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        admin.GroupsAsync(q, page, pageSize, ct);

    [HttpGet("files")]
    public Task<PageDto<AdminFileDto>> Files([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        admin.FilesAsync(page, pageSize, ct);

    [HttpGet("storage")]
    public Task<StorageSummaryDto> Storage(CancellationToken ct) => admin.StorageAsync(ct);

    [HttpPut("storage")]
    public Task<StorageSummaryDto> Limit(UploadLimitRequest request, CancellationToken ct) =>
        admin.SetUploadLimitAsync(User.GetUserId(), request.MaxMb, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

    [HttpGet("audit")]
    public Task<PageDto<AuditDto>> Audit([FromQuery] int page = 1, [FromQuery] int pageSize = 30, CancellationToken ct = default) =>
        admin.AuditAsync(page, pageSize, ct);

    [HttpGet("appearance")]
    public Task<PublicBrandingDto> Appearance(CancellationToken ct) => admin.BrandingAsync(ct);

    [HttpPut("appearance")]
    public Task<PublicBrandingDto> UpdateAppearance(UpdateAppearanceRequest request, CancellationToken ct) =>
        admin.UpdateAppearanceAsync(User.GetUserId(), request, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

    [HttpPost("appearance/asset")]
    public Task<PublicBrandingDto> Asset(AssetRequest request, CancellationToken ct) =>
        admin.SetAssetAsync(User.GetUserId(), request.Kind, request.FileId, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

    [HttpPost("appearance/reset")]
    public Task<PublicBrandingDto> Reset(CancellationToken ct) =>
        admin.ResetAppearanceAsync(User.GetUserId(), HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

    [HttpGet("menu")]
    public Task<List<MenuItemDto>> Menu(CancellationToken ct) => admin.MenuAsync(ct);

    [HttpPut("menu")]
    public Task<List<MenuItemDto>> UpdateMenu(UpdateMenuRequest request, CancellationToken ct) =>
        admin.UpdateMenuAsync(User.GetUserId(), request, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

    [HttpGet("icons")]
    public string[] Icons() => IconCatalog.Names;
}

public record UploadLimitRequest(int MaxMb);
public record AssetRequest(string Kind, Guid FileId);
