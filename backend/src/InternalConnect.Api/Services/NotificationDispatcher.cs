using System.Text.Json;
using System.Net;
using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Data;
using InternalConnect.Api.Domain;
using WebPush;

namespace InternalConnect.Api.Services;

public class VapidStore(AppDbContext db, IConfiguration configuration)
{
    public async Task<(string? PublicKey, string? PrivateKey, string Subject)> GetAsync(CancellationToken ct)
    {
        var subject = configuration["VAPID_SUBJECT"];
        if (string.IsNullOrWhiteSpace(subject))
            subject = "mailto:" + (configuration["ADMIN_EMAIL"] ?? "admin@internal.local");
        var envPublic = configuration["VAPID_PUBLIC_KEY"];
        var envPrivate = configuration["VAPID_PRIVATE_KEY"];
        if (!string.IsNullOrWhiteSpace(envPublic) && !string.IsNullOrWhiteSpace(envPrivate))
            return (envPublic, envPrivate, subject);

        var rows = await db.SystemSettings.AsNoTracking().Where(s => s.Key == "vapid.public" || s.Key == "vapid.private").ToListAsync(ct);
        var publicKey = rows.FirstOrDefault(s => s.Key == "vapid.public")?.Value;
        var privateKey = rows.FirstOrDefault(s => s.Key == "vapid.private")?.Value;
        return (publicKey, privateKey, subject);
    }
}

public class NotificationDispatcher(AppDbContext db, PresenceService presence, VapidStore vapidStore, ILogger<NotificationDispatcher> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task MessageAsync(Message message, string preview, IReadOnlyCollection<Guid> mentionedUserIds, bool mentionAll, CancellationToken ct)
    {
        if (message.Type == MessageType.System)
            return;

        var members = await db.ConversationMembers.AsNoTracking()
            .Where(m => m.ConversationId == message.ConversationId && m.LeftAt == null && m.UserId != message.SenderId)
            .Select(m => new { m.UserId, m.IsMuted })
            .ToListAsync(ct);
        if (members.Count == 0)
            return;

        var memberIds = members.Select(m => m.UserId).ToList();
        var settings = await db.NotificationSettings.AsNoTracking().Where(s => memberIds.Contains(s.UserId)).ToDictionaryAsync(s => s.UserId, ct);
        var sender = await db.Users.AsNoTracking().FirstAsync(u => u.Id == message.SenderId, ct);
        var nicks = await db.UserNicknames.AsNoTracking()
            .Where(n => n.TargetUserId == sender.Id && memberIds.Contains(n.OwnerUserId))
            .ToDictionaryAsync(n => n.OwnerUserId, n => n.Nickname, ct);
        var keys = await vapidStore.GetAsync(ct);
        var client = new WebPushClient();
        VapidDetails? vapid = null;
        if (!string.IsNullOrWhiteSpace(keys.PublicKey) && !string.IsNullOrWhiteSpace(keys.PrivateKey))
            vapid = new VapidDetails(keys.Subject, keys.PublicKey, keys.PrivateKey);

        foreach (var member in members)
        {
            var mentioned = mentionAll || mentionedUserIds.Contains(member.UserId);
            settings.TryGetValue(member.UserId, out var setting);
            var muted = member.IsMuted && !mentioned;
            if (!muted)
            {
                var title = nicks.GetValueOrDefault(member.UserId) ?? sender.DisplayName;
                var body = setting?.PreviewEnabled == false ? "Bạn có tin nhắn mới" : preview;
                db.UserNotifications.Add(new UserNotification
                {
                    UserId = member.UserId,
                    Type = mentioned ? "mention" : "message",
                    Title = title,
                    Body = body,
                    ConversationId = message.ConversationId,
                    MessageId = message.Id
                });

                var suppressed = setting != null && (!setting.SystemEnabled || !setting.DesktopEnabled || IsQuiet(setting));
                if (!suppressed && vapid != null && !await presence.IsOnlineAsync(member.UserId))
                    await PushAsync(client, vapid, member.UserId, title, body, message.ConversationId, ct);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task PushAsync(WebPushClient client, VapidDetails vapid, Guid userId, string title, string body, Guid conversationId, CancellationToken ct)
    {
        var subscriptions = await db.PushSubscriptions.Where(s => s.UserId == userId).ToListAsync(ct);
        var payload = JsonSerializer.Serialize(new { title, body, conversationId }, Json);
        foreach (var subscription in subscriptions)
        {
            try
            {
                await client.SendNotificationAsync(new WebPush.PushSubscription(subscription.Endpoint, subscription.P256dh, subscription.Auth), payload, vapid, ct);
            }
            catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                db.PushSubscriptions.Remove(subscription);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Không gửi được web push.");
            }
        }
    }

    public async Task<List<NotificationDto>> ListAsync(Guid userId, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 50);
        return await db.UserNotifications.AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(limit)
            .Select(n => new NotificationDto(n.Id, n.Type, n.Title, n.Body, n.ConversationId, n.MessageId, n.IsRead, n.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task MarkReadAsync(Guid userId, Guid? conversationId, CancellationToken ct)
    {
        var query = db.UserNotifications.Where(n => n.UserId == userId && !n.IsRead);
        if (conversationId != null)
            query = query.Where(n => n.ConversationId == conversationId);
        var rows = await query.ToListAsync(ct);
        foreach (var row in rows)
            row.IsRead = true;
        await db.SaveChangesAsync(ct);
    }

    public async Task SubscribeAsync(Guid userId, string endpoint, string p256dh, string auth, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(p256dh) || string.IsNullOrWhiteSpace(auth))
            throw Errors.Bad("PUSH", "Thông tin đăng ký push không hợp lệ.");
        var existing = await db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == endpoint, ct);
        if (existing == null)
        {
            db.PushSubscriptions.Add(new global::InternalConnect.Api.Domain.PushSubscription { UserId = userId, Endpoint = endpoint.Trim(), P256dh = p256dh.Trim(), Auth = auth.Trim() });
        }
        else
        {
            existing.UserId = userId;
            existing.P256dh = p256dh.Trim();
            existing.Auth = auth.Trim();
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task UnsubscribeAsync(Guid userId, string endpoint, CancellationToken ct)
    {
        var existing = await db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == endpoint && s.UserId == userId, ct);
        if (existing != null)
        {
            db.PushSubscriptions.Remove(existing);
            await db.SaveChangesAsync(ct);
        }
    }

    private static bool IsQuiet(NotificationSettings settings)
    {
        if (!settings.DoNotDisturb)
            return false;
        return settings.DoNotDisturbUntil == null || settings.DoNotDisturbUntil > DateTime.UtcNow;
    }
}
