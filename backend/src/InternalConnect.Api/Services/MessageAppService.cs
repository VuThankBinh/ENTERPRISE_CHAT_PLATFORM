using System.Text.RegularExpressions;
using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Data;
using InternalConnect.Api.Security;

namespace InternalConnect.Api.Services;

public class MessageAppService(
    AppDbContext db,
    UrlSigner urls,
    RealtimeEvents realtime,
    NotificationDispatcher notifications,
    ILogger<MessageAppService> logger)
{
    public Task PublishConversationAsync(Guid userId, ConversationDto dto, CancellationToken ct) =>
        realtime.ToUserAsync(userId, "conversation.updated", dto, ct);

    public async Task<MessagesPageDto> ListAsync(Guid userId, Guid conversationId, Guid? beforeId, int limit, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        limit = Math.Clamp(limit, 1, 100);
        var hidden = db.MessageHides.Where(h => h.UserId == userId).Select(h => h.MessageId);
        var query = db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId && !hidden.Contains(m.Id));
        if (beforeId != null)
        {
            var cursor = await db.Messages.AsNoTracking()
                .Where(m => m.Id == beforeId && m.ConversationId == conversationId)
                .Select(m => new { m.CreatedAt, m.Id })
                .FirstOrDefaultAsync(ct);
            if (cursor != null)
                query = query.Where(m => m.CreatedAt < cursor.CreatedAt || (m.CreatedAt == cursor.CreatedAt && m.Id < cursor.Id));
        }

        var ids = await query.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(limit + 1).Select(m => m.Id).ToListAsync(ct);
        var hasMore = ids.Count > limit;
        if (hasMore)
            ids = ids.Take(limit).ToList();
        ids.Reverse();
        return new MessagesPageDto(await MapAsync(ids, userId, conversationId, ct), hasMore);
    }

    public async Task<MessageDto> SendAsync(Guid userId, Guid conversationId, SendMessageRequest request, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        var clientId = TextRules.Clean(request.ClientMessageId, 64);
        if (clientId != null)
        {
            var existingId = await db.Messages.AsNoTracking()
                .Where(m => m.ConversationId == conversationId && m.SenderId == userId && m.ClientMessageId == clientId)
                .Select(m => (Guid?)m.Id)
                .FirstOrDefaultAsync(ct);
            if (existingId != null)
                return (await MapAsync([existingId.Value], userId, conversationId, ct)).First();
        }

        if (!Enum.TryParse<MessageType>(request.Type, true, out var type) || type == MessageType.System)
            throw Errors.Bad("TYPE", "Loại tin nhắn không hợp lệ.");

        var conversation = await db.Conversations.FirstAsync(c => c.Id == conversationId, ct);
        var content = TextRules.Clean(request.Content, 5000);
        var attachmentIds = (request.AttachmentIds ?? []).Distinct().Take(10).ToList();
        await ValidatePayloadAsync(userId, conversation, type, content, attachmentIds, request, ct);

        var message = new Message
        {
            Id = Guid.CreateVersion7(),
            ConversationId = conversationId,
            SenderId = userId,
            Type = type,
            Content = content,
            ReplyToMessageId = request.ReplyToMessageId,
            ClientMessageId = clientId,
            StickerId = type == MessageType.Sticker ? request.StickerId : null,
            GifUrl = type == MessageType.Gif ? request.GifUrl?.Trim() : null,
            GifPreviewUrl = type == MessageType.Gif ? request.GifPreviewUrl?.Trim() : null
        };
        db.Messages.Add(message);
        foreach (var fileId in attachmentIds)
            db.MessageAttachments.Add(new MessageAttachment { MessageId = message.Id, StoredFileId = fileId });

        var mentionIds = await AddMentionsAsync(message, conversation, userId, request.MentionUserIds, request.MentionAll, ct);
        if (type == MessageType.Poll)
            AddPoll(message, request.Poll!);

        var preview = await BuildPreviewAsync(type, content, false, ct);
        conversation.LastMessageAt = DateTime.UtcNow;
        conversation.LastMessagePreview = preview;
        var members = await db.ConversationMembers.Where(m => m.ConversationId == conversationId && m.LeftAt == null).ToListAsync(ct);
        foreach (var member in members.Where(m => m.UserId != userId))
            member.UnreadCount++;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (clientId != null)
        {
            db.ChangeTracker.Clear();
            var existingId = await db.Messages.Where(m => m.ConversationId == conversationId && m.SenderId == userId && m.ClientMessageId == clientId).Select(m => m.Id).FirstAsync(ct);
            return (await MapAsync([existingId], userId, conversationId, ct)).First();
        }

        var dto = (await MapAsync([message.Id], userId, conversationId, ct)).First();
        await BroadcastMessageAsync("message.created", dto, members.Select(m => m.UserId), ct);
        await BroadcastUnreadAsync(conversation, members, ct);
        try
        {
            await notifications.MessageAsync(message, preview, mentionIds, request.MentionAll && conversation.Type == ConversationType.Group, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không tạo được thông báo cho tin nhắn {MessageId}", message.Id);
        }
        return dto;
    }

    public async Task PostSystemAsync(Guid actorId, Guid conversationId, string content, CancellationToken ct)
    {
        var conversation = await db.Conversations.FirstAsync(c => c.Id == conversationId, ct);
        var message = new Message
        {
            Id = Guid.CreateVersion7(),
            ConversationId = conversationId,
            SenderId = actorId,
            Type = MessageType.System,
            Content = TextRules.Trim(content, 500)
        };
        db.Messages.Add(message);
        conversation.LastMessageAt = DateTime.UtcNow;
        conversation.LastMessagePreview = message.Content;
        var members = await db.ConversationMembers.Where(m => m.ConversationId == conversationId && m.LeftAt == null).ToListAsync(ct);
        foreach (var member in members.Where(m => m.UserId != actorId))
            member.UnreadCount++;
        await db.SaveChangesAsync(ct);
        var dto = (await MapAsync([message.Id], actorId, conversationId, ct)).First();
        await BroadcastMessageAsync("message.created", dto, members.Select(m => m.UserId), ct);
        await BroadcastUnreadAsync(conversation, members, ct);
    }

    public async Task<MessageDto> EditAsync(Guid userId, Guid messageId, EditMessageRequest request, CancellationToken ct)
    {
        var message = await db.Messages.Include(m => m.Conversation).FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw Errors.NotFound("Không tìm thấy tin nhắn.");
        await RequireMemberAsync(message.ConversationId, userId, ct);
        if (message.SenderId != userId || message.Type != MessageType.Text || message.IsUnsent)
            throw Errors.Forbidden("Bạn chỉ sửa được tin nhắn chữ của mình.");
        message.Content = TextRules.Required(request.Content, 5000, "Nội dung không được để trống.");
        message.IsEdited = true;
        message.EditedAt = DateTime.UtcNow;
        var oldMentions = await db.MessageMentions.Where(m => m.MessageId == message.Id).ToListAsync(ct);
        db.MessageMentions.RemoveRange(oldMentions);
        await AddMentionsAsync(message, message.Conversation, userId, request.MentionUserIds, request.MentionAll, ct);
        if (await IsLatestAsync(message, ct))
            message.Conversation.LastMessagePreview = await BuildPreviewAsync(message.Type, message.Content, false, ct);
        await db.SaveChangesAsync(ct);
        var dto = (await MapAsync([message.Id], userId, message.ConversationId, ct)).First();
        var ids = await ActiveMemberIdsAsync(message.ConversationId, ct);
        await BroadcastMessageAsync("message.updated", dto, ids, ct);
        return dto;
    }

    public async Task UnsendAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var message = await db.Messages.Include(m => m.Conversation).FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw Errors.NotFound("Không tìm thấy tin nhắn.");
        await RequireMemberAsync(message.ConversationId, userId, ct);
        if (message.SenderId != userId || message.Type == MessageType.System)
            throw Errors.Forbidden("Bạn chỉ thu hồi được tin nhắn của mình.");
        if (message.IsUnsent)
            return;
        message.IsUnsent = true;
        message.UnsentAt = DateTime.UtcNow;
        message.Content = null;
        message.GifUrl = null;
        message.GifPreviewUrl = null;
        message.StickerId = null;
        var reactions = await db.MessageReactions.Where(r => r.MessageId == message.Id).ToListAsync(ct);
        db.MessageReactions.RemoveRange(reactions);
        var members = await db.ConversationMembers.Where(m => m.ConversationId == message.ConversationId && m.LeftAt == null).ToListAsync(ct);
        foreach (var member in members.Where(m => m.UserId != userId && (m.LastReadAt == null || m.LastReadAt < message.CreatedAt)))
            member.UnreadCount = Math.Max(0, member.UnreadCount - 1);
        if (await IsLatestAsync(message, ct))
            message.Conversation.LastMessagePreview = "Tin nhắn đã được thu hồi";
        await db.SaveChangesAsync(ct);
        var dto = (await MapAsync([message.Id], userId, message.ConversationId, ct)).First();
        await BroadcastMessageAsync("message.unsent", dto, members.Select(m => m.UserId), ct);
        await BroadcastUnreadAsync(message.Conversation, members, ct);
    }

    public async Task HideAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw Errors.NotFound("Không tìm thấy tin nhắn.");
        var member = await RequireMemberAsync(message.ConversationId, userId, ct);
        var exists = await db.MessageHides.AnyAsync(h => h.MessageId == messageId && h.UserId == userId, ct);
        if (!exists)
            db.MessageHides.Add(new MessageHide { MessageId = messageId, UserId = userId });
        if (message.SenderId != userId && (member.LastReadAt == null || member.LastReadAt < message.CreatedAt))
            member.UnreadCount = Math.Max(0, member.UnreadCount - 1);
        await db.SaveChangesAsync(ct);
        await realtime.ToUserAsync(userId, "message.hidden", new { messageId, conversationId = message.ConversationId }, ct);
        await realtime.ToUserAsync(userId, "conversation.updated", new { id = message.ConversationId, unreadCount = member.UnreadCount }, ct);
    }

    public async Task ForwardAsync(Guid userId, Guid messageId, List<Guid> conversationIds, CancellationToken ct)
    {
        var source = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId && !m.IsUnsent, ct) ?? throw Errors.NotFound("Không thể chuyển tiếp tin nhắn này.");
        await RequireMemberAsync(source.ConversationId, userId, ct);
        var targets = conversationIds.Distinct().Where(id => id != Guid.Empty).Take(20).ToList();
        if (targets.Count == 0)
            throw Errors.Bad("FORWARD", "Chọn cuộc trò chuyện để chuyển tiếp.");
        foreach (var targetId in targets)
            await RequireMemberAsync(targetId, userId, ct);

        var attachments = await db.MessageAttachments.AsNoTracking().Where(a => a.MessageId == source.Id).Select(a => a.StoredFileId).ToListAsync(ct);
        Poll? poll = null;
        if (source.Type == MessageType.Poll)
            poll = await db.Polls.AsNoTracking().Include(p => p.Options).FirstOrDefaultAsync(p => p.MessageId == source.Id, ct);

        var created = new List<Message>();
        foreach (var targetId in targets)
        {
            var copy = new Message
            {
                Id = Guid.CreateVersion7(),
                ConversationId = targetId,
                SenderId = userId,
                Type = source.Type == MessageType.System ? MessageType.Text : source.Type,
                Content = source.Content,
                ForwardedFromMessageId = source.Id,
                StickerId = source.StickerId,
                GifUrl = source.GifUrl,
                GifPreviewUrl = source.GifPreviewUrl
            };
            db.Messages.Add(copy);
            foreach (var fileId in attachments)
                db.MessageAttachments.Add(new MessageAttachment { MessageId = copy.Id, StoredFileId = fileId });
            if (poll != null)
            {
                var copyPoll = new Poll { MessageId = copy.Id, Question = poll.Question, AllowMultiple = poll.AllowMultiple };
                foreach (var option in poll.Options.OrderBy(o => o.SortOrder))
                    copyPoll.Options.Add(new PollOption { Text = option.Text, SortOrder = option.SortOrder });
                db.Polls.Add(copyPoll);
            }
            created.Add(copy);
        }

        await db.SaveChangesAsync(ct);
        foreach (var copy in created)
        {
            var conversation = await db.Conversations.FirstAsync(c => c.Id == copy.ConversationId, ct);
            var members = await db.ConversationMembers.Where(m => m.ConversationId == copy.ConversationId && m.LeftAt == null).ToListAsync(ct);
            conversation.LastMessageAt = copy.CreatedAt == default ? DateTime.UtcNow : copy.CreatedAt;
            conversation.LastMessagePreview = await BuildPreviewAsync(copy.Type, copy.Content, false, ct);
            foreach (var member in members.Where(m => m.UserId != userId))
                member.UnreadCount++;
            await db.SaveChangesAsync(ct);
            var dto = (await MapAsync([copy.Id], userId, copy.ConversationId, ct)).First();
            await BroadcastMessageAsync("message.created", dto, members.Select(m => m.UserId), ct);
            await BroadcastUnreadAsync(conversation, members, ct);
            try
            {
                await notifications.MessageAsync(copy, conversation.LastMessagePreview ?? "Tin nhắn được chuyển tiếp", [], false, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Không tạo được thông báo chuyển tiếp.");
            }
        }
    }

    public async Task PinAsync(Guid userId, Guid messageId, bool pinned, CancellationToken ct)
    {
        var message = await db.Messages.Include(m => m.Conversation).FirstOrDefaultAsync(m => m.Id == messageId && !m.IsUnsent, ct) ?? throw Errors.NotFound("Không thể ghim tin nhắn này.");
        var member = await RequireMemberAsync(message.ConversationId, userId, ct);
        if (message.Conversation.Type == ConversationType.Group && member.Role == MemberRole.Member)
            throw Errors.Forbidden("Chỉ nhóm trưởng hoặc quản trị viên mới ghim được tin nhắn.");
        var existing = await db.MessagePins.FirstOrDefaultAsync(p => p.MessageId == messageId, ct);
        if (pinned && existing == null)
        {
            var count = await db.MessagePins.CountAsync(p => p.ConversationId == message.ConversationId, ct);
            if (count >= 50)
                throw Errors.Bad("PIN", "Mỗi cuộc trò chuyện chỉ ghim tối đa 50 tin nhắn.");
            db.MessagePins.Add(new MessagePin { MessageId = messageId, ConversationId = message.ConversationId, PinnedById = userId });
        }
        else if (!pinned && existing != null)
            db.MessagePins.Remove(existing);
        await db.SaveChangesAsync(ct);
        var ids = await ActiveMemberIdsAsync(message.ConversationId, ct);
        await realtime.ToUsersAsync(ids, "message.pinned", new { messageId, conversationId = message.ConversationId, pinned }, ct);
    }

    public async Task<List<MessageDto>> PinsAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        var hidden = db.MessageHides.Where(h => h.UserId == userId).Select(h => h.MessageId);
        var ids = await db.MessagePins.AsNoTracking()
            .Where(p => p.ConversationId == conversationId && !hidden.Contains(p.MessageId))
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => p.MessageId)
            .ToListAsync(ct);
        return await MapAsync(ids, userId, conversationId, ct);
    }

    public async Task FavoriteAsync(Guid userId, Guid messageId, bool favorite, CancellationToken ct)
    {
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId && !m.IsUnsent, ct) ?? throw Errors.NotFound();
        await RequireMemberAsync(message.ConversationId, userId, ct);
        var existing = await db.MessageFavorites.FirstOrDefaultAsync(f => f.MessageId == messageId && f.UserId == userId, ct);
        if (favorite && existing == null)
            db.MessageFavorites.Add(new MessageFavorite { MessageId = messageId, UserId = userId });
        else if (!favorite && existing != null)
            db.MessageFavorites.Remove(existing);
        await db.SaveChangesAsync(ct);
    }

    public async Task<MessagesPageDto> FavoritesAsync(Guid userId, Guid? beforeId, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 50);
        var memberOf = db.ConversationMembers.Where(m => m.UserId == userId && m.LeftAt == null).Select(m => m.ConversationId);
        var hidden = db.MessageHides.Where(h => h.UserId == userId).Select(h => h.MessageId);
        var query = db.MessageFavorites.AsNoTracking().Where(f => f.UserId == userId && !hidden.Contains(f.MessageId) && memberOf.Contains(f.Message.ConversationId) && !f.Message.IsUnsent);
        if (beforeId != null)
        {
            var cursor = await db.MessageFavorites.AsNoTracking()
                .Where(f => f.UserId == userId && f.MessageId == beforeId)
                .Select(f => (DateTime?)f.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (cursor != null)
                query = query.Where(f => f.CreatedAt < cursor);
        }
        var rows = await query.OrderByDescending(f => f.CreatedAt).Take(limit + 1)
            .Select(f => new { f.MessageId, f.Message.ConversationId })
            .ToListAsync(ct);
        var hasMore = rows.Count > limit;
        if (hasMore)
            rows = rows.Take(limit).ToList();
        var items = new List<MessageDto>();
        foreach (var group in rows.GroupBy(r => r.ConversationId))
        {
            var mapped = await MapAsync(group.Select(r => r.MessageId).ToList(), userId, group.Key, ct);
            items.AddRange(mapped);
        }
        var order = rows.Select(r => r.MessageId).ToList();
        items = items.OrderBy(m => order.IndexOf(m.Id)).ToList();
        return new MessagesPageDto(items, hasMore);
    }

    public async Task ReactAsync(Guid userId, Guid messageId, string emoji, bool add, CancellationToken ct)
    {
        if (!ReactionSet.IsAllowed(emoji))
            throw Errors.Bad("REACTION", "Biểu cảm không được hỗ trợ.");
        var message = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId && !m.IsUnsent, ct) ?? throw Errors.NotFound();
        await RequireMemberAsync(message.ConversationId, userId, ct);
        var existing = await db.MessageReactions.FirstOrDefaultAsync(r => r.MessageId == messageId && r.UserId == userId && r.Emoji == emoji, ct);
        if (add && existing == null)
            db.MessageReactions.Add(new MessageReaction { MessageId = messageId, UserId = userId, Emoji = emoji });
        else if (!add && existing != null)
            db.MessageReactions.Remove(existing);
        await db.SaveChangesAsync(ct);
        var reactions = await db.MessageReactions.AsNoTracking().Where(r => r.MessageId == messageId)
            .GroupBy(r => r.Emoji)
            .Select(g => new { emoji = g.Key, count = g.Count(), userIds = g.Select(x => x.UserId).ToList() })
            .ToListAsync(ct);
        var ids = await ActiveMemberIdsAsync(message.ConversationId, ct);
        await realtime.ToUsersAsync(ids, "message.reaction", new { messageId, conversationId = message.ConversationId, reactions }, ct);
    }

    public async Task<List<ReaderDto>> ReadersAsync(Guid userId, Guid messageId, CancellationToken ct)
    {
        var message = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId, ct) ?? throw Errors.NotFound();
        await RequireMemberAsync(message.ConversationId, userId, ct);
        var members = await db.ConversationMembers.AsNoTracking().Include(m => m.User)
            .Where(m => m.ConversationId == message.ConversationId && m.LeftAt == null && m.UserId != message.SenderId && m.LastReadAt != null && m.LastReadAt >= message.CreatedAt)
            .ToListAsync(ct);
        var reads = await db.MessageReads.AsNoTracking().Where(r => r.MessageId == messageId).ToDictionaryAsync(r => r.UserId, r => r.ReadAt, ct);
        return members.Select(m => new ReaderDto(
            m.UserId,
            m.User.DisplayName,
            m.User.AvatarFileId,
            m.User.AvatarFileId == null ? null : urls.Sign(m.User.AvatarFileId.Value, userId),
            reads.TryGetValue(m.UserId, out var at) ? at : m.LastReadAt!.Value)).ToList();
    }

    public async Task MarkReadAsync(Guid userId, Guid conversationId, Guid? messageId, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        var latest = messageId == null
            ? await db.Messages.Where(m => m.ConversationId == conversationId).OrderByDescending(m => m.CreatedAt).FirstOrDefaultAsync(ct)
            : await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId && m.ConversationId == conversationId, ct);
        if (latest == null)
            return;
        if (member.LastReadAt != null && member.LastReadAt >= latest.CreatedAt && member.UnreadCount == 0)
            return;

        var ids = await db.Messages.Where(m => m.ConversationId == conversationId && m.CreatedAt <= latest.CreatedAt && m.SenderId != userId && !m.IsUnsent)
            .OrderByDescending(m => m.CreatedAt)
            .Take(300)
            .Select(m => m.Id)
            .ToListAsync(ct);
        var existing = await db.MessageReads.Where(r => r.UserId == userId && ids.Contains(r.MessageId)).Select(r => r.MessageId).ToListAsync(ct);
        foreach (var id in ids.Except(existing))
            db.MessageReads.Add(new MessageRead { MessageId = id, UserId = userId, ReadAt = DateTime.UtcNow });
        member.LastReadAt = latest.CreatedAt;
        member.LastReadMessageId = latest.Id;
        member.UnreadCount = await db.Messages.CountAsync(m => m.ConversationId == conversationId && m.CreatedAt > latest.CreatedAt && m.SenderId != userId && !m.IsUnsent, ct);
        var notes = await db.UserNotifications.Where(n => n.UserId == userId && n.ConversationId == conversationId && !n.IsRead).ToListAsync(ct);
        foreach (var note in notes)
            note.IsRead = true;
        await db.SaveChangesAsync(ct);
        var memberIds = await ActiveMemberIdsAsync(conversationId, ct);
        await realtime.ToUsersAsync(memberIds, "message.read", new { conversationId, userId, messageId = latest.Id, readAt = member.LastReadAt }, ct);
        await realtime.ToUserAsync(userId, "conversation.updated", new { id = conversationId, unreadCount = member.UnreadCount }, ct);
    }

    public async Task<List<MessageDto>> SearchAsync(Guid userId, Guid conversationId, string query, int limit, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        var term = (query ?? "").Trim();
        if (term.Length < 1)
            return [];
        limit = Math.Clamp(limit, 1, 50);
        var escaped = term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        var hidden = db.MessageHides.Where(h => h.UserId == userId).Select(h => h.MessageId);
        var ids = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && !m.IsUnsent && m.Content != null && !hidden.Contains(m.Id)
                && EF.Functions.ILike(m.Content, "%" + escaped + "%", "\\"))
            .OrderByDescending(m => m.CreatedAt)
            .Take(limit)
            .Select(m => m.Id)
            .ToListAsync(ct);
        ids.Reverse();
        return await MapAsync(ids, userId, conversationId, ct);
    }

    public async Task<List<AttachmentDto>> MediaAsync(Guid userId, Guid conversationId, string? kind, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        var hidden = db.MessageHides.Where(h => h.UserId == userId).Select(h => h.MessageId);
        var query = db.MessageAttachments.AsNoTracking().Include(a => a.StoredFile)
            .Where(a => a.Message.ConversationId == conversationId && !a.Message.IsUnsent && !hidden.Contains(a.MessageId));
        if (kind == "image")
            query = query.Where(a => a.StoredFile.ContentType.StartsWith("image/"));
        else if (kind == "video")
            query = query.Where(a => a.StoredFile.ContentType.StartsWith("video/"));
        var rows = await query.OrderByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct);
        return rows.Select(a => new AttachmentDto(a.Id, a.StoredFileId, a.StoredFile.OriginalName, a.StoredFile.ContentType, a.StoredFile.Size, urls.Sign(a.StoredFileId, userId))).ToList();
    }

    public async Task VoteAsync(Guid userId, Guid pollId, List<Guid> optionIds, CancellationToken ct)
    {
        var poll = await db.Polls.Include(p => p.Options).ThenInclude(o => o.Votes).FirstOrDefaultAsync(p => p.Id == pollId, ct) ?? throw Errors.NotFound("Không tìm thấy bình chọn.");
        var message = await db.Messages.FirstAsync(m => m.Id == poll.MessageId, ct);
        if (message.IsUnsent)
            throw Errors.Bad("POLL", "Bình chọn đã được thu hồi.");
        await RequireMemberAsync(message.ConversationId, userId, ct);
        var choices = optionIds.Distinct().ToList();
        if (!poll.AllowMultiple && choices.Count > 1)
            throw Errors.Bad("POLL", "Bình chọn này chỉ chọn một phương án.");
        var valid = poll.Options.Select(o => o.Id).ToHashSet();
        if (choices.Any(id => !valid.Contains(id)))
            throw Errors.Bad("POLL", "Phương án không hợp lệ.");
        var existing = poll.Options.SelectMany(o => o.Votes).Where(v => v.UserId == userId).ToList();
        db.PollVotes.RemoveRange(existing);
        foreach (var choice in choices)
            db.PollVotes.Add(new PollVote { PollOptionId = choice, UserId = userId });
        await db.SaveChangesAsync(ct);
        var fresh = await db.Polls.AsNoTracking().Include(p => p.Options).ThenInclude(o => o.Votes).FirstAsync(p => p.Id == pollId, ct);
        var ids = await ActiveMemberIdsAsync(message.ConversationId, ct);
        await realtime.ToUsersAsync(ids, "poll.updated", new
        {
            messageId = message.Id,
            conversationId = message.ConversationId,
            pollId = fresh.Id,
            options = fresh.Options.OrderBy(o => o.SortOrder).Select(o => new { id = o.Id, text = o.Text, userIds = o.Votes.Select(v => v.UserId).ToList() })
        }, ct);
    }

    private async Task ValidatePayloadAsync(Guid userId, Conversation conversation, MessageType type, string? content, List<Guid> attachmentIds, SendMessageRequest request, CancellationToken ct)
    {
        if (request.ReplyToMessageId != null)
        {
            var replyOk = await db.Messages.AnyAsync(m => m.Id == request.ReplyToMessageId && m.ConversationId == conversation.Id && !m.IsUnsent, ct);
            var hidden = await db.MessageHides.AnyAsync(h => h.MessageId == request.ReplyToMessageId && h.UserId == userId, ct);
            if (!replyOk || hidden)
                throw Errors.Bad("REPLY", "Không thể trả lời tin nhắn này.");
        }

        if (type is MessageType.Image or MessageType.Video or MessageType.File)
        {
            if (attachmentIds.Count == 0)
                throw Errors.Bad("FILE", "Tin nhắn tệp cần có tệp đính kèm.");
            var files = await db.StoredFiles.Where(f => attachmentIds.Contains(f.Id)).ToListAsync(ct);
            if (files.Count != attachmentIds.Count || files.Any(f => f.UploadedById != userId || f.Purpose != "attachment"))
                throw Errors.Bad("FILE", "Tệp đính kèm không hợp lệ.");
            var linked = await db.MessageAttachments.AnyAsync(a => attachmentIds.Contains(a.StoredFileId), ct);
            if (linked)
                throw Errors.Bad("FILE", "Tệp đã được gửi.");
        }
        else if (attachmentIds.Count > 0)
            throw Errors.Bad("FILE", "Loại tin nhắn này không nhận tệp.");

        if (type == MessageType.Text && string.IsNullOrWhiteSpace(content))
            throw Errors.Bad("CONTENT", "Nội dung không được để trống.");
        if (type == MessageType.Sticker)
        {
            var sticker = await db.Stickers.Include(s => s.Pack).FirstOrDefaultAsync(s => s.Id == request.StickerId, ct) ?? throw Errors.Bad("STICKER", "Sticker không tồn tại.");
            if (!sticker.Pack.IsPublic && sticker.Pack.OwnerUserId != userId)
                throw Errors.Forbidden("Bạn không dùng được sticker này.");
        }
        if (type == MessageType.Gif && (!TextRules.IsSafeGifUrl(request.GifUrl) || !TextRules.IsSafeGifUrl(request.GifPreviewUrl)))
            throw Errors.Bad("GIF", "Đường dẫn GIF không hợp lệ.");
        if (type == MessageType.Poll)
        {
            if (request.Poll == null)
                throw Errors.Bad("POLL", "Thiếu nội dung bình chọn.");
            var options = request.Poll.Options.Select(o => TextRules.Clean(o, 200)).Where(o => o != null).Distinct().ToList();
            if (string.IsNullOrWhiteSpace(TextRules.Clean(request.Poll.Question, 300)) || options.Count < 2 || options.Count > 10)
                throw Errors.Bad("POLL", "Bình chọn cần câu hỏi và từ 2 đến 10 phương án.");
        }
    }

    private async Task<List<Guid>> AddMentionsAsync(Message message, Conversation conversation, Guid userId, List<Guid>? requested, bool mentionAll, CancellationToken ct)
    {
        var ids = (requested ?? []).Where(id => id != userId).Distinct().ToList();
        if (mentionAll && conversation.Type != ConversationType.Group)
            mentionAll = false;
        if (ids.Count > 0)
        {
            var members = await db.ConversationMembers.Where(m => m.ConversationId == conversation.Id && m.LeftAt == null && ids.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(ct);
            if (members.Count != ids.Count)
                throw Errors.Bad("MENTION", "Chỉ nhắc được thành viên trong cuộc trò chuyện.");
            foreach (var id in members)
                db.MessageMentions.Add(new MessageMention { MessageId = message.Id, UserId = id });
        }
        if (mentionAll)
            db.MessageMentions.Add(new MessageMention { MessageId = message.Id, IsAll = true });
        return ids;
    }

    private void AddPoll(Message message, PollCreateRequest request)
    {
        var poll = new Poll
        {
            MessageId = message.Id,
            Question = TextRules.Required(request.Question, 300, "Câu hỏi không được để trống."),
            AllowMultiple = request.AllowMultiple
        };
        var options = request.Options.Select(o => TextRules.Clean(o, 200)).Where(o => o != null).Distinct().ToList();
        for (var i = 0; i < options.Count; i++)
            poll.Options.Add(new PollOption { Text = options[i]!, SortOrder = i });
        message.Type = MessageType.Poll;
        db.Polls.Add(poll);
    }

    private async Task<string> BuildPreviewAsync(MessageType type, string? content, bool unsent, CancellationToken ct)
    {
        if (type != MessageType.Text || string.IsNullOrWhiteSpace(content))
            return TextRules.Preview(type, content, unsent);
        var rendered = content.Replace("@[all]", "@Tất cả");
        var ids = Regex.Matches(rendered, @"@\[([0-9a-fA-F-]{36})\]").Select(m => Guid.Parse(m.Groups[1].Value)).Distinct().ToList();
        if (ids.Count > 0)
        {
            var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
            rendered = Regex.Replace(rendered, @"@\[([0-9a-fA-F-]{36})\]", match =>
            {
                var id = Guid.Parse(match.Groups[1].Value);
                return "@" + (names.TryGetValue(id, out var name) ? name : "Thành viên");
            });
        }
        return TextRules.Trim(rendered, 120) ?? "Tin nhắn";
    }

    private async Task<List<MessageDto>> MapAsync(IReadOnlyList<Guid> orderedIds, Guid viewerId, Guid conversationId, CancellationToken ct)
    {
        if (orderedIds.Count == 0)
            return [];
        var messages = await db.Messages.AsNoTracking().Where(m => orderedIds.Contains(m.Id)).ToListAsync(ct);
        var byId = messages.ToDictionary(m => m.Id);
        var senderIds = messages.Select(m => m.SenderId).Distinct().ToList();
        var senders = await db.Users.AsNoTracking().Where(u => senderIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var groupNicks = await db.ConversationMembers.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && senderIds.Contains(m.UserId))
            .ToDictionaryAsync(m => m.UserId, m => m.Nickname, ct);
        var attachments = await db.MessageAttachments.AsNoTracking().Include(a => a.StoredFile).Where(a => orderedIds.Contains(a.MessageId)).ToListAsync(ct);
        var reactions = await db.MessageReactions.AsNoTracking().Where(r => orderedIds.Contains(r.MessageId)).ToListAsync(ct);
        var mentions = await db.MessageMentions.AsNoTracking().Where(m => orderedIds.Contains(m.MessageId)).ToListAsync(ct);
        var mentionUserIds = mentions.Where(m => m.UserId != null).Select(m => m.UserId!.Value).Distinct().ToList();
        var mentionNames = await db.Users.AsNoTracking().Where(u => mentionUserIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var pins = (await db.MessagePins.AsNoTracking().Where(p => orderedIds.Contains(p.MessageId)).Select(p => p.MessageId).ToListAsync(ct)).ToHashSet();
        var favorites = (await db.MessageFavorites.AsNoTracking().Where(f => f.UserId == viewerId && orderedIds.Contains(f.MessageId)).Select(f => f.MessageId).ToListAsync(ct)).ToHashSet();
        var polls = await db.Polls.AsNoTracking().Include(p => p.Options).ThenInclude(o => o.Votes).Where(p => orderedIds.Contains(p.MessageId)).ToListAsync(ct);
        var readMembers = await db.ConversationMembers.AsNoTracking().Where(m => m.ConversationId == conversationId && m.LeftAt == null).Select(m => new { m.UserId, m.LastReadAt }).ToListAsync(ct);
        var replyIds = messages.Where(m => m.ReplyToMessageId != null).Select(m => m.ReplyToMessageId!.Value).Distinct().ToList();
        var replies = await db.Messages.AsNoTracking().Where(m => replyIds.Contains(m.Id)).ToListAsync(ct);
        var replySenders = await db.Users.AsNoTracking().Where(u => replies.Select(r => r.SenderId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var stickerIds = messages.Where(m => m.StickerId != null && !m.IsUnsent).Select(m => m.StickerId!.Value).Distinct().ToList();
        var stickers = await db.Stickers.AsNoTracking().Where(s => stickerIds.Contains(s.Id)).ToListAsync(ct);
        var stickerFiles = await db.StoredFiles.AsNoTracking().Where(f => stickers.Select(s => s.FileId).Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);

        var result = new List<MessageDto>();
        foreach (var id in orderedIds)
        {
            if (!byId.TryGetValue(id, out var message))
                continue;
            senders.TryGetValue(message.SenderId, out var sender);
            var unsent = message.IsUnsent;
            ReplyDto? reply = null;
            if (message.ReplyToMessageId != null)
            {
                var source = replies.FirstOrDefault(r => r.Id == message.ReplyToMessageId);
                if (source != null)
                    reply = new ReplyDto(source.Id, replySenders.GetValueOrDefault(source.SenderId) ?? "Thành viên", source.Type.ToString(), source.IsUnsent ? null : TextRules.Trim(source.Content, 160), source.IsUnsent);
            }
            StickerBriefDto? sticker = null;
            if (!unsent && message.StickerId != null)
            {
                var found = stickers.FirstOrDefault(s => s.Id == message.StickerId);
                if (found != null && stickerFiles.TryGetValue(found.FileId, out var file))
                    sticker = new StickerBriefDto(found.Id, file.IsPublic ? $"/api/public/files/{file.Id}" : urls.Sign(file.Id, viewerId), found.Emoji);
            }
            var poll = polls.FirstOrDefault(p => p.MessageId == message.Id);
            result.Add(new MessageDto(
                message.Id,
                message.ConversationId,
                message.SenderId,
                sender?.DisplayName ?? "Thành viên",
                sender?.AvatarFileId,
                sender?.AvatarFileId == null ? null : urls.Sign(sender.AvatarFileId.Value, viewerId),
                groupNicks.GetValueOrDefault(message.SenderId),
                message.Type.ToString(),
                unsent ? null : message.Content,
                message.CreatedAt,
                message.IsEdited,
                message.EditedAt,
                unsent,
                message.ReplyToMessageId,
                reply,
                message.ForwardedFromMessageId != null,
                message.ClientMessageId,
                unsent ? [] : attachments.Where(a => a.MessageId == message.Id).Select(a => new AttachmentDto(a.Id, a.StoredFileId, a.StoredFile.OriginalName, a.StoredFile.ContentType, a.StoredFile.Size, urls.Sign(a.StoredFileId, viewerId))).ToList(),
                unsent ? [] : reactions.Where(r => r.MessageId == message.Id).GroupBy(r => r.Emoji).Select(g => new ReactionDto(g.Key, g.Count(), g.Any(x => x.UserId == viewerId), g.Select(x => x.UserId).ToList())).ToList(),
                unsent ? [] : mentions.Where(m => m.MessageId == message.Id).Select(m => new MentionDto(m.UserId, m.IsAll, m.IsAll ? "Tất cả" : mentionNames.GetValueOrDefault(m.UserId ?? Guid.Empty) ?? "Thành viên")).ToList(),
                readMembers.Count(m => m.UserId != message.SenderId && m.LastReadAt != null && m.LastReadAt >= message.CreatedAt),
                pins.Contains(message.Id),
                favorites.Contains(message.Id),
                sticker,
                unsent ? null : message.GifUrl,
                unsent ? null : message.GifPreviewUrl,
                unsent || poll == null ? null : new PollDto(
                    poll.Id,
                    poll.Question,
                    poll.AllowMultiple,
                    poll.Options.OrderBy(o => o.SortOrder).Select(o => new PollOptionDto(o.Id, o.Text, o.Votes.Count, o.Votes.Any(v => v.UserId == viewerId))).ToList(),
                    poll.Options.SelectMany(o => o.Votes).Select(v => v.UserId).Distinct().Count())));
        }
        return result;
    }

    private async Task<ConversationMember> RequireMemberAsync(Guid conversationId, Guid userId, CancellationToken ct) =>
        await db.ConversationMembers.Include(m => m.Conversation)
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.UserId == userId && m.LeftAt == null && !m.Conversation.IsDeleted, ct)
        ?? throw Errors.Forbidden("Bạn không còn trong cuộc trò chuyện này.");

    private async Task<bool> IsLatestAsync(Message message, CancellationToken ct)
    {
        var latest = await db.Messages.Where(m => m.ConversationId == message.ConversationId).OrderByDescending(m => m.CreatedAt).Select(m => m.Id).FirstOrDefaultAsync(ct);
        return latest == message.Id;
    }

    private async Task<List<Guid>> ActiveMemberIdsAsync(Guid conversationId, CancellationToken ct) =>
        await db.ConversationMembers.Where(m => m.ConversationId == conversationId && m.LeftAt == null).Select(m => m.UserId).ToListAsync(ct);

    private async Task BroadcastMessageAsync(string eventName, MessageDto dto, IEnumerable<Guid> userIds, CancellationToken ct) =>
        await realtime.ToUsersAsync(userIds, eventName, dto, ct);

    private async Task BroadcastUnreadAsync(Conversation conversation, List<ConversationMember> members, CancellationToken ct)
    {
        foreach (var member in members)
        {
            await realtime.ToUserAsync(member.UserId, "conversation.updated", new
            {
                id = conversation.Id,
                lastMessagePreview = conversation.LastMessagePreview,
                lastMessageAt = conversation.LastMessageAt,
                unreadCount = member.UnreadCount
            }, ct);
        }
    }

}
