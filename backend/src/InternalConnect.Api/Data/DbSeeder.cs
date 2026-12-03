using System.Text;
using InternalConnect.Api.Common;
using InternalConnect.Api.Security;
using InternalConnect.Api.Services;
using InternalConnect.Api.Storage;
using WebPush;

namespace InternalConnect.Api.Data;

public class DbSeeder(AppDbContext db, IFileStorage storage, IConfiguration configuration, ILogger<DbSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        await SeedSettingsAsync(ct);
        await SeedAdminAsync(ct);
        await SeedVapidAsync(ct);
        await SeedStickersAsync(ct);
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        async Task Set(string key, string value)
        {
            if (!await db.SystemSettings.AnyAsync(s => s.Key == key, ct))
                db.SystemSettings.Add(new SystemSetting { Key = key, Value = value, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        }

        await Set("system.name", "Internal Connect");
        await Set("system.notificationIcon", "Bell");
        await Set("system.iconSet", "lucide");
        if (!await db.SystemThemes.AnyAsync(ct))
            db.SystemThemes.Add(new SystemTheme { Name = "Mặc định", PrimaryColor = "#0084FF", SecondaryColor = "#E4E6EB", IsActive = true });
        if (!await db.SystemMenuItems.AnyAsync(ct))
        {
            foreach (var item in DefaultMenu.Items)
                db.SystemMenuItems.Add(item());
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedAdminAsync(CancellationToken ct)
    {
        var email = (configuration["ADMIN_EMAIL"] ?? "").Trim().ToLowerInvariant();
        var password = configuration["ADMIN_PASSWORD"] ?? "";
        var name = string.IsNullOrWhiteSpace(configuration["ADMIN_DISPLAY_NAME"]) ? "Quản trị viên" : configuration["ADMIN_DISPLAY_NAME"]!.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Chưa có ADMIN_EMAIL hoặc ADMIN_PASSWORD. Bỏ qua tạo tài khoản quản trị.");
            return;
        }
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            return;
        TextRules.EnsurePassword(password);
        db.Users.Add(new User
        {
            Email = email,
            UserName = "admin",
            PasswordHash = PasswordHasher.Hash(password),
            DisplayName = name,
            Role = UserRole.Admin,
            MustChangePassword = true,
            Profile = new UserProfile(),
            Settings = new UserSettings(),
            NotificationSettings = new NotificationSettings()
        });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Đã tạo tài khoản quản trị {Email}. Người dùng phải đổi mật khẩu khi đăng nhập lần đầu.", email);
    }

    private async Task SeedVapidAsync(CancellationToken ct)
    {
        var hasEnv = !string.IsNullOrWhiteSpace(configuration["VAPID_PUBLIC_KEY"]) && !string.IsNullOrWhiteSpace(configuration["VAPID_PRIVATE_KEY"]);
        if (hasEnv || await db.SystemSettings.AnyAsync(s => s.Key == "vapid.public", ct))
            return;
        var keys = VapidHelper.GenerateVapidKeys();
        var now = DateTime.UtcNow;
        db.SystemSettings.Add(new SystemSetting { Key = "vapid.public", Value = keys.PublicKey, CreatedAt = now, UpdatedAt = now });
        db.SystemSettings.Add(new SystemSetting { Key = "vapid.private", Value = keys.PrivateKey, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Đã tạo khóa Web Push và lưu trong database.");
    }

    private async Task SeedStickersAsync(CancellationToken ct)
    {
        if (await db.StickerPacks.AnyAsync(p => p.Name == "Cơ bản" && p.OwnerUserId == null, ct))
            return;
        try
        {
            var pack = new StickerPack { Id = Guid.CreateVersion7(), Name = "Cơ bản", IsPublic = true };
            db.StickerPacks.Add(pack);
            var index = 0;
            foreach (var (emoji, svg) in BasicStickers)
            {
                var bytes = Encoding.UTF8.GetBytes(svg);
                var file = new StoredFile
                {
                    Id = Guid.CreateVersion7(),
                    StorageKey = $"sticker/{Guid.CreateVersion7():N}.svg",
                    OriginalName = $"{emoji}.svg",
                    ContentType = "image/svg+xml",
                    Size = bytes.Length,
                    UploadedById = Guid.Empty,
                    Purpose = "sticker",
                    IsPublic = false
                };
                await using var stream = new MemoryStream(bytes);
                await storage.PutAsync(file.StorageKey, stream, file.ContentType, ct);
                db.StoredFiles.Add(file);
                var sticker = new Sticker { PackId = pack.Id, FileId = file.Id, Emoji = emoji };
                db.Stickers.Add(sticker);
                if (index == 0)
                    pack.CoverFileId = file.Id;
                index++;
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không tạo được bộ sticker mặc định.");
            db.ChangeTracker.Clear();
        }
    }

    private static readonly (string Emoji, string Svg)[] BasicStickers =
    [
        ("👍", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><rect width="128" height="128" rx="28" fill="#E8F3FF"/><path d="M52 104V58l-12 2c-6 1-10-6-7-11l16-28c2-4 8-5 11-2l4 6c2 3 6 4 9 3 8-2 18 2 20 11l6 28c2 8-4 16-12 16H78" fill="#F6C56B" stroke="#3A3A3A" stroke-width="4" stroke-linejoin="round"/><path d="M48 62h10v42H48a8 8 0 0 1-8-8V70a8 8 0 0 1 8-8z" fill="#F0A202" stroke="#3A3A3A" stroke-width="4"/></svg>"""),
        ("❤️", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><rect width="128" height="128" rx="28" fill="#FFE8EE"/><path d="M64 104s-36-22-36-48c0-14 10-24 22-24 8 0 14 4 14 4s6-4 14-4c12 0 22 10 22 24 0 26-36 48-36 48z" fill="#F0436A"/></svg>"""),
        ("😂", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><circle cx="64" cy="64" r="52" fill="#FFD93D"/><path d="M34 58c8-16 20-16 28 0" stroke="#3A3A3A" stroke-width="5" fill="none" stroke-linecap="round"/><path d="M66 58c8-16 20-16 28 0" stroke="#3A3A3A" stroke-width="5" fill="none" stroke-linecap="round"/><path d="M40 78c8 18 40 18 48 0" stroke="#3A3A3A" stroke-width="5" fill="none" stroke-linecap="round"/><path d="M30 70c6 8 4 14-2 16" stroke="#7EC8FF" stroke-width="4" fill="none" stroke-linecap="round"/><path d="M98 70c-6 8-4 14 2 16" stroke="#7EC8FF" stroke-width="4" fill="none" stroke-linecap="round"/></svg>"""),
        ("😮", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><circle cx="64" cy="64" r="52" fill="#FFD93D"/><circle cx="46" cy="54" r="6" fill="#3A3A3A"/><circle cx="82" cy="54" r="6" fill="#3A3A3A"/><ellipse cx="64" cy="82" rx="12" ry="16" fill="#3A3A3A"/></svg>"""),
        ("😢", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><circle cx="64" cy="64" r="52" fill="#FFD93D"/><circle cx="46" cy="56" r="6" fill="#3A3A3A"/><circle cx="82" cy="56" r="6" fill="#3A3A3A"/><path d="M46 86c8-12 28-12 36 0" stroke="#3A3A3A" stroke-width="5" fill="none" stroke-linecap="round"/><path d="M86 66c2 10-2 16-8 18" stroke="#7EC8FF" stroke-width="4" fill="none" stroke-linecap="round"/></svg>"""),
        ("😡", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><circle cx="64" cy="64" r="52" fill="#FFB020"/><path d="M30 46l24 10" stroke="#3A3A3A" stroke-width="5" stroke-linecap="round"/><path d="M98 46L74 56" stroke="#3A3A3A" stroke-width="5" stroke-linecap="round"/><circle cx="46" cy="62" r="6" fill="#3A3A3A"/><circle cx="82" cy="62" r="6" fill="#3A3A3A"/><path d="M46 90c8-10 28-10 36 0" stroke="#3A3A3A" stroke-width="5" fill="none" stroke-linecap="round"/></svg>"""),
        ("🎉", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><rect width="128" height="128" rx="28" fill="#F4F0FF"/><path d="M28 100l28-62 18 18-46 44z" fill="#7C5CFF"/><path d="M58 40l8-16M78 48l16-8M70 28l6 8M86 36l-8 6" stroke="#F0436A" stroke-width="4" stroke-linecap="round"/><circle cx="96" cy="70" r="6" fill="#22A06B"/><circle cx="84" cy="86" r="5" fill="#F0A202"/></svg>"""),
        ("⭐", """<svg xmlns="http://www.w3.org/2000/svg" width="128" height="128" viewBox="0 0 128 128"><rect width="128" height="128" rx="28" fill="#FFF6D8"/><path d="M64 22l10 24 26 3-19 17 5 26-22-13-22 13 5-26-19-17 26-3z" fill="#F0A202"/></svg>""")
    ];
}
