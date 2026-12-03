using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Data;
using InternalConnect.Api.Hubs;
using InternalConnect.Api.Security;
using Microsoft.AspNetCore.SignalR;

namespace InternalConnect.Api.Services;

public class AdminService(AppDbContext db, PresenceService presence, AuditService audit, IHubContext<ChatHub> hub, IConfiguration configuration)
{
    public async Task<AdminStatsDto> StatsAsync(CancellationToken ct)
    {
        var start = DateTime.UtcNow.Date.AddDays(-6);
        var grouped = await db.Messages.AsNoTracking()
            .Where(m => m.CreatedAt >= start && m.Type != MessageType.System)
            .GroupBy(m => new { m.CreatedAt.Year, m.CreatedAt.Month, m.CreatedAt.Day })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Day, Count = g.Count() })
            .ToListAsync(ct);
        var days = Enumerable.Range(0, 7).Select(offset =>
        {
            var day = start.AddDays(offset);
            var found = grouped.FirstOrDefault(g => g.Year == day.Year && g.Month == day.Month && g.Day == day.Day);
            return new DayCountDto(day, found?.Count ?? 0);
        }).ToList();
        return new AdminStatsDto(
            await db.Users.CountAsync(u => !u.IsDeleted, ct),
            await presence.OnlineCountAsync(),
            await db.Messages.LongCountAsync(ct),
            await db.Conversations.CountAsync(c => c.Type == ConversationType.Group && !c.IsDeleted, ct),
            await db.StoredFiles.SumAsync(f => (long?)f.Size, ct) ?? 0,
            days);
    }

    public async Task<PageDto<AdminUserDto>> UsersAsync(string? query, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var users = db.Users.AsNoTracking().Include(u => u.Profile).AsQueryable();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            users = users.Where(u => u.DisplayName.ToLower().Contains(term) || u.Email.ToLower().Contains(term));
        }
        var total = await users.CountAsync(ct);
        var rows = await users.OrderBy(u => u.DisplayName).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var online = await presence.OnlineUsersAsync();
        var items = rows.Select(u => new AdminUserDto(u.Id, u.Email, u.DisplayName, u.Role.ToString(), u.IsLocked, u.IsDeleted, u.Profile?.Department, u.Profile?.JobTitle, u.CreatedAt, u.LastSeenAt, online.Contains(u.Id))).ToList();
        return new PageDto<AdminUserDto>(items, total, page, pageSize);
    }

    public async Task<AdminUserDto> CreateUserAsync(Guid actorId, CreateUserRequest request, string? ip, CancellationToken ct)
    {
        var email = (request.Email ?? "").Trim().ToLowerInvariant();
        if (!email.Contains('@') || email.Length > 256)
            throw Errors.Bad("EMAIL", "Email không hợp lệ.");
        TextRules.EnsurePassword(request.Password);
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw Errors.Conflict("Email đã tồn tại.");
        if (!Enum.TryParse<UserRole>(request.Role, true, out var role))
            throw Errors.Bad("ROLE", "Vai trò không hợp lệ.");
        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Email = email,
            UserName = await UniqueUserNameAsync(email.Split('@')[0], ct),
            PasswordHash = PasswordHasher.Hash(request.Password),
            DisplayName = TextRules.Required(request.DisplayName, 120, "Tên hiển thị không được để trống."),
            Role = role,
            MustChangePassword = true,
            Profile = new UserProfile { Department = TextRules.Clean(request.Department, 120), JobTitle = TextRules.Clean(request.JobTitle, 120) },
            Settings = new UserSettings(),
            NotificationSettings = new NotificationSettings()
        };
        db.Users.Add(user);
        audit.Add(actorId, "user.created", "User", user.Id.ToString(), email, ip);
        await db.SaveChangesAsync(ct);
        return new AdminUserDto(user.Id, user.Email, user.DisplayName, user.Role.ToString(), false, false, user.Profile.Department, user.Profile.JobTitle, user.CreatedAt, null, false);
    }

    public async Task LockAsync(Guid actorId, Guid userId, bool locked, string? ip, CancellationToken ct)
    {
        if (actorId == userId)
            throw Errors.Bad("USER", "Không thể tự khóa tài khoản đang dùng.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct) ?? throw Errors.NotFound();
        user.IsLocked = locked;
        if (locked)
        {
            var sessions = await db.UserSessions.Where(s => s.UserId == userId && s.RevokedAt == null).ToListAsync(ct);
            foreach (var session in sessions)
                session.RevokedAt = DateTime.UtcNow;
        }
        audit.Add(actorId, locked ? "user.locked" : "user.unlocked", "User", userId.ToString(), null, ip);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetRoleAsync(Guid actorId, Guid userId, string role, string? ip, CancellationToken ct)
    {
        if (!Enum.TryParse<UserRole>(role, true, out var next))
            throw Errors.Bad("ROLE", "Vai trò không hợp lệ.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct) ?? throw Errors.NotFound();
        if (user.Role == UserRole.Admin && next != UserRole.Admin)
        {
            var admins = await db.Users.CountAsync(u => u.Role == UserRole.Admin && !u.IsDeleted && u.Id != userId, ct);
            if (admins == 0)
                throw Errors.Bad("ROLE", "Hệ thống cần ít nhất một quản trị viên.");
        }
        user.Role = next;
        audit.Add(actorId, "user.role", "User", userId.ToString(), next.ToString(), ip);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteUserAsync(Guid actorId, Guid userId, string? ip, CancellationToken ct)
    {
        if (actorId == userId)
            throw Errors.Bad("USER", "Không thể tự xóa tài khoản đang dùng.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct) ?? throw Errors.NotFound();
        if (user.Role == UserRole.Admin && await db.Users.CountAsync(u => u.Role == UserRole.Admin && !u.IsDeleted && u.Id != userId, ct) == 0)
            throw Errors.Bad("USER", "Không thể xóa quản trị viên cuối cùng.");
        user.IsDeleted = true;
        user.DeletedAt = DateTime.UtcNow;
        user.IsLocked = true;
        var sessions = await db.UserSessions.Where(s => s.UserId == userId && s.RevokedAt == null).ToListAsync(ct);
        foreach (var session in sessions)
            session.RevokedAt = DateTime.UtcNow;
        audit.Add(actorId, "user.deleted", "User", userId.ToString(), null, ip);
        await db.SaveChangesAsync(ct);
    }

    public async Task<PageDto<AdminGroupDto>> GroupsAsync(string? query, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var groups = db.Conversations.AsNoTracking().Where(c => c.Type == ConversationType.Group && !c.IsDeleted);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            groups = groups.Where(c => c.Name != null && c.Name.ToLower().Contains(term));
        }
        var total = await groups.CountAsync(ct);
        var rows = await groups.OrderByDescending(c => c.LastMessageAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var members = await db.ConversationMembers.Where(m => ids.Contains(m.ConversationId) && m.LeftAt == null).GroupBy(m => m.ConversationId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var messages = await db.Messages.Where(m => ids.Contains(m.ConversationId)).GroupBy(m => m.ConversationId).Select(g => new { g.Key, Count = g.LongCount() }).ToListAsync(ct);
        var items = rows.Select(r => new AdminGroupDto(
            r.Id,
            r.Name,
            members.FirstOrDefault(m => m.Key == r.Id)?.Count ?? 0,
            messages.FirstOrDefault(m => m.Key == r.Id)?.Count ?? 0,
            r.CreatedAt,
            r.LastMessageAt)).ToList();
        return new PageDto<AdminGroupDto>(items, total, page, pageSize);
    }

    public async Task<PageDto<AdminFileDto>> FilesAsync(int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var total = await db.StoredFiles.CountAsync(ct);
        var rows = await db.StoredFiles.AsNoTracking().OrderByDescending(f => f.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var userIds = rows.Select(r => r.UploadedById).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var items = rows.Select(r => new AdminFileDto(r.Id, r.OriginalName, r.ContentType, r.Size, r.Purpose, names.GetValueOrDefault(r.UploadedById) ?? "Không rõ", r.CreatedAt)).ToList();
        return new PageDto<AdminFileDto>(items, total, page, pageSize);
    }

    public async Task<StorageSummaryDto> StorageAsync(CancellationToken ct)
    {
        var grouped = await db.StoredFiles.GroupBy(f => f.Purpose).Select(g => new PurposeUsageDto(g.Key, g.Count(), g.Sum(x => x.Size))).ToListAsync(ct);
        var hard = int.TryParse(configuration["MAX_UPLOAD_MB"], out var value) ? value : 25;
        var setting = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "uploads.maxMb", ct);
        var max = setting != null && int.TryParse(setting.Value, out var soft) ? Math.Min(soft, hard) : hard;
        return new StorageSummaryDto(grouped.Sum(g => g.Bytes), grouped.Sum(g => g.Count), Math.Clamp(max, 1, 200), grouped);
    }

    public async Task<StorageSummaryDto> SetUploadLimitAsync(Guid actorId, int maxMb, string? ip, CancellationToken ct)
    {
        var hard = int.TryParse(configuration["MAX_UPLOAD_MB"], out var value) ? value : 25;
        var chosen = Math.Clamp(maxMb, 1, Math.Clamp(hard, 1, 200));
        await UpsertAsync("uploads.maxMb", chosen.ToString(), ct);
        audit.Add(actorId, "storage.limit", "SystemSetting", "uploads.maxMb", chosen.ToString(), ip);
        await db.SaveChangesAsync(ct);
        return await StorageAsync(ct);
    }

    public async Task<PageDto<AuditDto>> AuditAsync(int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var total = await db.AuditLogs.CountAsync(ct);
        var rows = await db.AuditLogs.AsNoTracking().OrderByDescending(a => a.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var userIds = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var items = rows.Select(r => new AuditDto(r.Id, r.UserId, r.UserId == null ? null : names.GetValueOrDefault(r.UserId.Value), r.Action, r.EntityType, r.EntityId, r.Details, r.IpAddress, r.CreatedAt)).ToList();
        return new PageDto<AuditDto>(items, total, page, pageSize);
    }

    public async Task<PublicBrandingDto> BrandingAsync(CancellationToken ct)
    {
        var settings = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var theme = await db.SystemThemes.AsNoTracking().FirstOrDefaultAsync(t => t.IsActive, ct);
        string? Url(string key) => Guid.TryParse(settings.GetValueOrDefault(key), out var id) ? $"/api/public/files/{id}" : null;
        return new PublicBrandingDto(
            settings.GetValueOrDefault("system.name") ?? "Internal Connect",
            theme?.PrimaryColor ?? "#0084FF",
            theme?.SecondaryColor ?? "#E4E6EB",
            Url("system.logoFileId"),
            Url("system.faviconFileId"),
            Url("system.appIconFileId"),
            Url("system.loginLogoFileId"),
            settings.GetValueOrDefault("system.notificationIcon") ?? "Bell",
            settings.GetValueOrDefault("system.iconSet") ?? "lucide");
    }

    public async Task<List<MenuItemDto>> MenuAsync(CancellationToken ct) =>
        await db.SystemMenuItems.AsNoTracking().OrderBy(m => m.SortOrder)
            .Select(m => new MenuItemDto(m.Id, m.Key, m.Label, m.IconName, m.IconSet, m.Route, m.SortOrder, m.IsVisible, m.RequiresAdmin))
            .ToListAsync(ct);

    public async Task<PublicBrandingDto> UpdateAppearanceAsync(Guid actorId, UpdateAppearanceRequest request, string? ip, CancellationToken ct)
    {
        var name = TextRules.Required(request.SystemName, 40, "Tên hệ thống không được để trống.");
        var primary = TextRules.Color(request.PrimaryColor) ?? throw Errors.Bad("COLOR", "Thiếu màu chủ đạo.");
        var secondary = TextRules.Color(request.SecondaryColor) ?? throw Errors.Bad("COLOR", "Thiếu màu phụ.");
        if (!IconCatalog.IsAllowed(request.NotificationIcon))
            throw Errors.Bad("ICON", "Icon thông báo không nằm trong thư viện.");
        if (!string.Equals(request.IconSet, "lucide", StringComparison.OrdinalIgnoreCase))
            throw Errors.Bad("ICON", "Bộ icon hỗ trợ hiện tại là Lucide.");
        await UpsertAsync("system.name", name, ct);
        await UpsertAsync("system.notificationIcon", request.NotificationIcon, ct);
        await UpsertAsync("system.iconSet", "lucide", ct);
        var theme = await db.SystemThemes.FirstOrDefaultAsync(t => t.IsActive, ct) ?? new SystemTheme { IsActive = true, Name = "Mặc định" };
        if (theme.Id == Guid.Empty)
            db.SystemThemes.Add(theme);
        theme.PrimaryColor = primary;
        theme.SecondaryColor = secondary;
        audit.Add(actorId, "appearance.updated", "SystemTheme", theme.Id.ToString(), name, ip);
        await db.SaveChangesAsync(ct);
        var branding = await BrandingAsync(ct);
        await hub.Clients.All.SendAsync("appearance.updated", branding, ct);
        return branding;
    }

    public async Task<PublicBrandingDto> SetAssetAsync(Guid actorId, string kind, Guid fileId, string? ip, CancellationToken ct)
    {
        var key = kind switch
        {
            "logo" => "system.logoFileId",
            "favicon" => "system.faviconFileId",
            "appIcon" => "system.appIconFileId",
            "loginLogo" => "system.loginLogoFileId",
            _ => throw Errors.Bad("ASSET", "Loại tài sản giao diện không hợp lệ.")
        };
        var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId && f.Purpose == "branding" && f.UploadedById == actorId, ct)
            ?? throw Errors.Bad("FILE", "Tệp nhận diện không hợp lệ.");
        await UpsertAsync(key, file.Id.ToString(), ct);
        audit.Add(actorId, "appearance.asset", "StoredFile", file.Id.ToString(), kind, ip);
        await db.SaveChangesAsync(ct);
        var branding = await BrandingAsync(ct);
        await hub.Clients.All.SendAsync("appearance.updated", branding, ct);
        return branding;
    }

    public async Task<PublicBrandingDto> ResetAppearanceAsync(Guid actorId, string? ip, CancellationToken ct)
    {
        await UpsertAsync("system.name", "Internal Connect", ct);
        await UpsertAsync("system.notificationIcon", "Bell", ct);
        await UpsertAsync("system.iconSet", "lucide", ct);
        foreach (var key in new[] { "system.logoFileId", "system.faviconFileId", "system.appIconFileId", "system.loginLogoFileId" })
            await UpsertAsync(key, "", ct);
        var theme = await db.SystemThemes.FirstOrDefaultAsync(t => t.IsActive, ct);
        if (theme != null)
        {
            theme.PrimaryColor = "#0084FF";
            theme.SecondaryColor = "#E4E6EB";
        }
        var menu = await db.SystemMenuItems.ToListAsync(ct);
        db.SystemMenuItems.RemoveRange(menu);
        foreach (var item in DefaultMenu.Items)
            db.SystemMenuItems.Add(item());
        audit.Add(actorId, "appearance.reset", "SystemTheme", null, null, ip);
        await db.SaveChangesAsync(ct);
        var branding = await BrandingAsync(ct);
        await hub.Clients.All.SendAsync("appearance.updated", branding, ct);
        return branding;
    }

    public async Task<List<MenuItemDto>> UpdateMenuAsync(Guid actorId, UpdateMenuRequest request, string? ip, CancellationToken ct)
    {
        var rows = await db.SystemMenuItems.ToListAsync(ct);
        foreach (var item in request.Items)
        {
            var row = rows.FirstOrDefault(r => r.Id == item.Id) ?? throw Errors.NotFound("Không tìm thấy mục menu.");
            if (!IconCatalog.IsAllowed(item.IconName))
                throw Errors.Bad("ICON", $"Icon {item.IconName} không có trong thư viện Lucide được phép.");
            row.Label = TextRules.Required(item.Label, 80, "Nhãn menu không được để trống.");
            row.IconName = item.IconName;
            row.SortOrder = item.SortOrder;
            row.IsVisible = item.IsVisible;
        }
        audit.Add(actorId, "menu.updated", "SystemMenuItem", null, null, ip);
        await db.SaveChangesAsync(ct);
        await hub.Clients.All.SendAsync("menu.updated", await MenuAsync(ct), ct);
        return await MenuAsync(ct);
    }

    private async Task UpsertAsync(string key, string? value, CancellationToken ct)
    {
        var row = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row == null)
            db.SystemSettings.Add(new SystemSetting { Key = key, Value = value, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        else
        {
            row.Value = value;
            row.UpdatedAt = DateTime.UtcNow;
        }
    }

    private async Task<string> UniqueUserNameAsync(string seed, CancellationToken ct)
    {
        var cleaned = new string(seed.ToLowerInvariant().Where(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_').ToArray());
        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = "user";
        cleaned = cleaned.Length > 40 ? cleaned[..40] : cleaned;
        var name = cleaned;
        var suffix = 1;
        while (await db.Users.AnyAsync(u => u.UserName == name, ct))
            name = $"{cleaned}{suffix++}";
        return name;
    }
}

public static class DefaultMenu
{
    public static IEnumerable<Func<SystemMenuItem>> Items =>
    [
        () => Item("chats", "Tin nhắn", "MessageCircle", "/", 0, false),
        () => Item("contacts", "Danh bạ", "Users", "/?panel=contacts", 1, false),
        () => Item("settings", "Cài đặt", "Settings", "/settings", 2, false),
        () => Item("admin", "Quản trị", "Shield", "/admin", 3, true)
    ];

    private static SystemMenuItem Item(string key, string label, string icon, string route, int order, bool admin) => new()
    {
        Key = key,
        Label = label,
        IconName = icon,
        IconSet = "lucide",
        Route = route,
        SortOrder = order,
        IsVisible = true,
        RequiresAdmin = admin
    };
}
