using InternalConnect.Api.Data;
using InternalConnect.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using StackExchange.Redis;

namespace InternalConnect.Api.Services;

public class PresenceService(IConnectionMultiplexer redis, IHubContext<ChatHub> hub, ILogger<PresenceService> logger)
{
    private IDatabase Db => redis.GetDatabase();

    public async Task ConnectedAsync(Guid userId, string connectionId)
    {
        try
        {
            var count = await Db.HashIncrementAsync("presence:counts", userId.ToString());
            await Db.SetAddAsync("presence:online", userId.ToString());
            await Db.SetAddAsync(ConnKey(userId), connectionId);
            if (count == 1)
                await hub.Clients.All.SendAsync("presence", new { userId, online = true });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không cập nhật được trạng thái online.");
        }
    }

    public async Task<bool> DisconnectedAsync(Guid userId, string connectionId)
    {
        try
        {
            await Db.SetRemoveAsync(ConnKey(userId), connectionId);
            var count = await Db.HashDecrementAsync("presence:counts", userId.ToString());
            if (count <= 0)
            {
                await Db.HashDeleteAsync("presence:counts", userId.ToString());
                await Db.SetRemoveAsync("presence:online", userId.ToString());
                await hub.Clients.All.SendAsync("presence", new { userId, online = false, lastSeenAt = DateTime.UtcNow });
                return true;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không cập nhật được trạng thái offline.");
        }
        return false;
    }

    public async Task<bool> IsOnlineAsync(Guid userId)
    {
        try
        {
            return await Db.SetContainsAsync("presence:online", userId.ToString());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không đọc được presence.");
            return false;
        }
    }

    public async Task<HashSet<Guid>> OnlineUsersAsync()
    {
        try
        {
            var values = await Db.SetMembersAsync("presence:online");
            return values.Select(v => Guid.TryParse(v.ToString(), out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToHashSet();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không đọc được danh sách online.");
            return [];
        }
    }

    public async Task<int> OnlineCountAsync()
    {
        try
        {
            return (int)await Db.SetLengthAsync("presence:online");
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public async Task<int> FailedLoginCountAsync(string email)
    {
        try
        {
            var value = await Db.StringGetAsync(FailKey(email));
            return value.HasValue && int.TryParse(value.ToString(), out var count) ? count : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public async Task RegisterFailedLoginAsync(string email)
    {
        try
        {
            var key = FailKey(email);
            var count = await Db.StringIncrementAsync(key);
            if (count == 1)
                await Db.KeyExpireAsync(key, TimeSpan.FromMinutes(15));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không ghi được bộ đếm đăng nhập.");
        }
    }

    public async Task ClearFailedLoginAsync(string email)
    {
        try
        {
            await Db.KeyDeleteAsync(FailKey(email));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không xóa được bộ đếm đăng nhập.");
        }
    }

    private static string ConnKey(Guid userId) => $"presence:conns:{userId}";
    private static string FailKey(string email) => $"login-fail:{email.Trim().ToLowerInvariant()}";
}

public class RealtimeEvents(IHubContext<ChatHub> hub)
{
    public Task ToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default) =>
        hub.Clients.Group($"user:{userId}").SendAsync(eventName, payload, ct);

    public async Task ToUsersAsync(IEnumerable<Guid> userIds, string eventName, object payload, CancellationToken ct = default)
    {
        foreach (var userId in userIds.Distinct())
            await ToUserAsync(userId, eventName, payload, ct);
    }
}

public class AuditService(AppDbContext db)
{
    public void Add(Guid? userId, string action, string? entityType, string? entityId, string? details, string? ip)
    {
        db.AuditLogs.Add(new Domain.AuditLog
        {
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            IpAddress = ip,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
    }
}
