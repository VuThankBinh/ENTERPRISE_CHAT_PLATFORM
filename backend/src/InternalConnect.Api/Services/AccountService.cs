using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Data;
using InternalConnect.Api.Domain;
using InternalConnect.Api.Security;

namespace InternalConnect.Api.Services;

public class AccountService(AppDbContext db, PresenceService presence, UrlSigner urls)
{
    public async Task<MeDto> MeAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.Profile).Include(u => u.Settings).Include(u => u.NotificationSettings)
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct) ?? throw Errors.NotFound("Không tìm thấy tài khoản.");
        return ToMe(user, await presence.IsOnlineAsync(userId));
    }

    public MeDto ToMe(User user, bool online)
    {
        user.Settings ??= new UserSettings();
        user.NotificationSettings ??= new NotificationSettings();
        return new MeDto(ToUser(user, online, null), ToSettings(user.Settings), ToNotifications(user.NotificationSettings));
    }

    public async Task<MeDto> UpdateProfileAsync(Guid userId, UpdateProfileRequest request, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.Profile).Include(u => u.Settings).Include(u => u.NotificationSettings)
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, ct) ?? throw Errors.NotFound();
        user.DisplayName = TextRules.Required(request.DisplayName, 120, "Tên hiển thị không được để trống.");
        user.Profile ??= new UserProfile { UserId = userId };
        user.Profile.Phone = TextRules.Clean(request.Phone, 32);
        user.Profile.Department = TextRules.Clean(request.Department, 120);
        user.Profile.JobTitle = TextRules.Clean(request.JobTitle, 120);
        user.Profile.Bio = TextRules.Clean(request.Bio, 500);
        await db.SaveChangesAsync(ct);
        return ToMe(user, await presence.IsOnlineAsync(userId));
    }

    public async Task<MeDto> SetAvatarAsync(Guid userId, Guid fileId, CancellationToken ct)
    {
        var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId && f.UploadedById == userId && f.Purpose == "avatar", ct)
            ?? throw Errors.Bad("FILE", "Ảnh đại diện không hợp lệ.");
        var user = await db.Users.Include(u => u.Profile).Include(u => u.Settings).Include(u => u.NotificationSettings)
            .FirstAsync(u => u.Id == userId, ct);
        user.AvatarFileId = file.Id;
        await db.SaveChangesAsync(ct);
        return ToMe(user, await presence.IsOnlineAsync(userId));
    }

    public async Task<UserSettingsDto> UpdateSettingsAsync(Guid userId, UpdateUserSettingsRequest request, CancellationToken ct)
    {
        if (request.Theme is not ("light" or "dark"))
            throw Errors.Bad("THEME", "Giao diện chỉ hỗ trợ sáng hoặc tối.");
        var settings = await db.UserSettings.FirstOrDefaultAsync(s => s.UserId == userId, ct) ?? throw Errors.NotFound();
        settings.Theme = request.Theme;
        settings.PrimaryColor = TextRules.Color(request.PrimaryColor);
        settings.SentBubbleColor = TextRules.Color(request.SentBubbleColor);
        settings.ReceivedBubbleColor = TextRules.Color(request.ReceivedBubbleColor);
        await db.SaveChangesAsync(ct);
        return ToSettings(settings);
    }

    public async Task<UserSettingsDto> ResetSettingsAsync(Guid userId, CancellationToken ct)
    {
        var settings = await db.UserSettings.FirstAsync(s => s.UserId == userId, ct);
        settings.Theme = "light";
        settings.PrimaryColor = null;
        settings.SentBubbleColor = null;
        settings.ReceivedBubbleColor = null;
        await db.SaveChangesAsync(ct);
        return ToSettings(settings);
    }

    public async Task<NotificationSettingsDto> UpdateNotificationsAsync(Guid userId, UpdateNotificationSettingsRequest request, CancellationToken ct)
    {
        if (request.SoundId is not ("ting" or "pop" or "chime"))
            throw Errors.Bad("SOUND", "Âm thanh không hợp lệ.");
        var settings = await db.NotificationSettings.FirstAsync(s => s.UserId == userId, ct);
        settings.SystemEnabled = request.SystemEnabled;
        settings.SoundEnabled = request.SoundEnabled;
        settings.SoundId = request.SoundId;
        settings.Volume = Math.Clamp(request.Volume, 0, 1);
        settings.DesktopEnabled = request.DesktopEnabled;
        settings.PreviewEnabled = request.PreviewEnabled;
        settings.DoNotDisturb = request.DoNotDisturb;
        settings.DoNotDisturbUntil = request.DoNotDisturbUntil?.ToUniversalTime();
        await db.SaveChangesAsync(ct);
        return ToNotifications(settings);
    }

    public async Task<List<UserDto>> SearchAsync(Guid userId, string? query, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 50);
        var q = db.Users.AsNoTracking().Include(u => u.Profile).Where(u => !u.IsDeleted && !u.IsLocked);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim().ToLowerInvariant();
            q = q.Where(u => u.DisplayName.ToLower().Contains(term) || u.Email.ToLower().Contains(term)
                || (u.Profile != null && u.Profile.Department != null && u.Profile.Department.ToLower().Contains(term)));
        }
        var users = await q.OrderBy(u => u.DisplayName).Take(limit).ToListAsync(ct);
        var ids = users.Select(u => u.Id).ToList();
        var nicks = await db.UserNicknames.AsNoTracking().Where(n => n.OwnerUserId == userId && ids.Contains(n.TargetUserId))
            .ToDictionaryAsync(n => n.TargetUserId, n => n.Nickname, ct);
        var online = await presence.OnlineUsersAsync();
        return users.Select(u => ToUser(u, online.Contains(u.Id), nicks.GetValueOrDefault(u.Id))).ToList();
    }

    public async Task<List<UserNickname>> NicknamesAsync(Guid userId, CancellationToken ct) =>
        await db.UserNicknames.AsNoTracking().Where(n => n.OwnerUserId == userId).ToListAsync(ct);

    public async Task SetNicknameAsync(Guid userId, Guid targetUserId, string nickname, CancellationToken ct)
    {
        if (userId == targetUserId)
            throw Errors.Bad("NICKNAME", "Không đặt biệt danh cho chính mình.");
        var cleaned = TextRules.Required(nickname, 80, "Biệt danh không được để trống.");
        var exists = await db.Users.AnyAsync(u => u.Id == targetUserId && !u.IsDeleted, ct);
        if (!exists)
            throw Errors.NotFound("Không tìm thấy nhân viên.");
        var row = await db.UserNicknames.FirstOrDefaultAsync(n => n.OwnerUserId == userId && n.TargetUserId == targetUserId, ct);
        if (row == null)
            db.UserNicknames.Add(new UserNickname { OwnerUserId = userId, TargetUserId = targetUserId, Nickname = cleaned });
        else
            row.Nickname = cleaned;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteNicknameAsync(Guid userId, Guid targetUserId, CancellationToken ct)
    {
        var row = await db.UserNicknames.FirstOrDefaultAsync(n => n.OwnerUserId == userId && n.TargetUserId == targetUserId, ct);
        if (row != null)
        {
            db.UserNicknames.Remove(row);
            await db.SaveChangesAsync(ct);
        }
    }

    public UserDto ToUser(User user, bool online, string? nickname) => new(
        user.Id,
        user.Email,
        user.DisplayName,
        user.Role.ToString(),
        user.AvatarFileId,
        user.AvatarFileId == null ? null : urls.Sign(user.AvatarFileId.Value, user.Id),
        user.Profile?.Phone,
        user.Profile?.Department,
        user.Profile?.JobTitle,
        user.Profile?.Bio,
        user.IsLocked,
        user.MustChangePassword,
        user.LastSeenAt,
        online,
        nickname);

    private static UserSettingsDto ToSettings(UserSettings settings) =>
        new(settings.Theme, settings.PrimaryColor, settings.SentBubbleColor, settings.ReceivedBubbleColor, settings.Language);

    private static NotificationSettingsDto ToNotifications(NotificationSettings settings) =>
        new(settings.SystemEnabled, settings.SoundEnabled, settings.SoundId, settings.Volume, settings.DesktopEnabled, settings.PreviewEnabled, settings.DoNotDisturb, settings.DoNotDisturbUntil);
}
