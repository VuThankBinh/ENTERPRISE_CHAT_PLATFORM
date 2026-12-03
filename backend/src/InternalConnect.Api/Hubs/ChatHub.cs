using InternalConnect.Api.Data;
using InternalConnect.Api.Security;
using InternalConnect.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace InternalConnect.Api.Hubs;

[Authorize]
public class ChatHub(AppDbContext db, PresenceService presence) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = Context.User!.GetUserId();
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
        await presence.ConnectedAsync(userId, Context.ConnectionId);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user != null)
        {
            user.LastSeenAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        var online = await presence.OnlineUsersAsync();
        await Clients.Caller.SendAsync("presence.snapshot", online);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var userId = Context.User.GetUserId();
            var offline = await presence.DisconnectedAsync(userId, Context.ConnectionId);
            if (offline)
            {
                var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
                if (user != null)
                {
                    user.LastSeenAt = DateTime.UtcNow;
                    await db.SaveChangesAsync();
                }
            }
        }
        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinConversation(Guid conversationId)
    {
        var userId = Context.User!.GetUserId();
        var allowed = await db.ConversationMembers.AnyAsync(m => m.ConversationId == conversationId && m.UserId == userId && m.LeftAt == null && !m.Conversation.IsDeleted);
        if (!allowed)
            throw new HubException("Bạn không còn trong cuộc trò chuyện này.");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"conv:{conversationId}");
    }

    public Task LeaveConversation(Guid conversationId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"conv:{conversationId}");

    public async Task Typing(Guid conversationId, bool isTyping)
    {
        var userId = Context.User!.GetUserId();
        var allowed = await db.ConversationMembers.AnyAsync(m => m.ConversationId == conversationId && m.UserId == userId && m.LeftAt == null);
        if (!allowed)
            return;
        var name = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayName).FirstAsync();
        await Clients.OthersInGroup($"conv:{conversationId}").SendAsync("typing", new { conversationId, userId, displayName = name, isTyping });
    }
}
