using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Data;
using InternalConnect.Api.Security;

namespace InternalConnect.Api.Services;

public class ConversationAppService(AppDbContext db, PresenceService presence, UrlSigner urls, MessageAppService messages, AuditService audit)
{
    public async Task<List<ConversationDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.ConversationMembers.AsNoTracking()
            .Where(m => m.UserId == userId && m.LeftAt == null && !m.Conversation.IsDeleted)
            .Select(m => new MemberRow(
                m.ConversationId,
                m.UnreadCount,
                m.IsMuted,
                m.Role,
                m.Conversation.Type,
                m.Conversation.Name,
                m.Conversation.AvatarFileId,
                m.Conversation.LastMessageAt,
                m.Conversation.LastMessagePreview,
                m.Conversation.Members.Count(x => x.LeftAt == null)))
            .ToListAsync(ct);
        return await MapManyAsync(userId, rows, ct);
    }

    public async Task<ConversationDetailDto> GetAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        var conversation = await MapOneAsync(userId, conversationId, ct) ?? throw Errors.NotFound("Không tìm thấy cuộc trò chuyện.");
        var members = await MembersAsync(userId, conversationId, ct);
        return new ConversationDetailDto(conversation, members);
    }

    public async Task<ConversationDetailDto> CreateDirectAsync(Guid userId, Guid otherUserId, CancellationToken ct)
    {
        if (userId == otherUserId)
            throw Errors.Bad("DIRECT", "Không thể tạo cuộc trò chuyện với chính mình.");
        var other = await db.Users.FirstOrDefaultAsync(u => u.Id == otherUserId && !u.IsDeleted && !u.IsLocked, ct)
            ?? throw Errors.NotFound("Không tìm thấy nhân viên.");
        var key = DirectKey(userId, other.Id);
        var existing = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.DirectKey == key && !c.IsDeleted, ct);
        if (existing != null)
            return await GetAsync(userId, existing.Id, ct);

        var conversation = new Conversation
        {
            Id = Guid.CreateVersion7(),
            Type = ConversationType.Direct,
            DirectKey = key,
            CreatedById = userId
        };
        db.Conversations.Add(conversation);
        db.ConversationMembers.Add(Member(conversation.Id, userId, MemberRole.Member));
        db.ConversationMembers.Add(Member(conversation.Id, other.Id, MemberRole.Member));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var again = await db.Conversations.AsNoTracking().FirstAsync(c => c.DirectKey == key, ct);
            return await GetAsync(userId, again.Id, ct);
        }
        return await GetAsync(userId, conversation.Id, ct);
    }

    public async Task<ConversationDetailDto> CreateGroupAsync(Guid userId, string name, List<Guid> memberIds, string? ip, CancellationToken ct)
    {
        var title = TextRules.Required(name, 120, "Tên nhóm không được để trống.");
        var ids = memberIds.Where(id => id != userId).Distinct().Take(200).ToList();
        if (ids.Count == 0)
            throw Errors.Bad("GROUP", "Nhóm cần ít nhất một thành viên khác.");
        var users = await db.Users.Where(u => ids.Contains(u.Id) && !u.IsDeleted && !u.IsLocked).Select(u => u.Id).ToListAsync(ct);
        if (users.Count != ids.Count)
            throw Errors.Bad("GROUP", "Có thành viên không hợp lệ.");

        var conversation = new Conversation
        {
            Id = Guid.CreateVersion7(),
            Type = ConversationType.Group,
            Name = title,
            CreatedById = userId
        };
        db.Conversations.Add(conversation);
        db.ConversationMembers.Add(Member(conversation.Id, userId, MemberRole.Owner));
        foreach (var id in ids)
            db.ConversationMembers.Add(Member(conversation.Id, id, MemberRole.Member));
        await db.SaveChangesAsync(ct);
        var actor = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayName).FirstAsync(ct);
        await messages.PostSystemAsync(userId, conversation.Id, $"{actor} đã tạo nhóm", ct);
        audit.Add(userId, "group.created", "Conversation", conversation.Id.ToString(), title, ip);
        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, conversation.Id, ct);
    }

    public async Task<ConversationDetailDto> RenameAsync(Guid userId, Guid conversationId, string name, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        EnsureGroupManager(member);
        member.Conversation.Name = TextRules.Required(name, 120, "Tên nhóm không được để trống.");
        await db.SaveChangesAsync(ct);
        var actor = await DisplayNameAsync(userId, ct);
        await messages.PostSystemAsync(userId, conversationId, $"{actor} đã đổi tên nhóm thành {member.Conversation.Name}", ct);
        await BroadcastMetaAsync(conversationId, ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<ConversationDetailDto> SetAvatarAsync(Guid userId, Guid conversationId, Guid fileId, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        EnsureGroupManager(member);
        var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId && f.UploadedById == userId && f.Purpose == "avatar", ct)
            ?? throw Errors.Bad("FILE", "Ảnh nhóm không hợp lệ.");
        member.Conversation.AvatarFileId = file.Id;
        await db.SaveChangesAsync(ct);
        var actor = await DisplayNameAsync(userId, ct);
        await messages.PostSystemAsync(userId, conversationId, $"{actor} đã đổi ảnh nhóm", ct);
        await BroadcastMetaAsync(conversationId, ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<ConversationDetailDto> AddMembersAsync(Guid userId, Guid conversationId, List<Guid> userIds, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        EnsureGroupManager(member);
        var ids = userIds.Distinct().Where(id => id != userId).Take(100).ToList();
        var users = await db.Users.Where(u => ids.Contains(u.Id) && !u.IsDeleted && !u.IsLocked).ToListAsync(ct);
        if (users.Count == 0)
            throw Errors.Bad("GROUP", "Không có thành viên hợp lệ để thêm.");
        var existing = await db.ConversationMembers.Where(m => m.ConversationId == conversationId && ids.Contains(m.UserId)).ToListAsync(ct);
        var addedNames = new List<string>();
        foreach (var user in users)
        {
            var row = existing.FirstOrDefault(m => m.UserId == user.Id);
            if (row == null)
            {
                db.ConversationMembers.Add(Member(conversationId, user.Id, MemberRole.Member));
                addedNames.Add(user.DisplayName);
            }
            else if (row.LeftAt != null)
            {
                row.LeftAt = null;
                row.Role = MemberRole.Member;
                row.JoinedAt = DateTime.UtcNow;
                row.UnreadCount = 0;
                addedNames.Add(user.DisplayName);
            }
        }
        if (addedNames.Count == 0)
            throw Errors.Conflict("Những người này đã ở trong nhóm.");
        await db.SaveChangesAsync(ct);
        var actor = await DisplayNameAsync(userId, ct);
        await messages.PostSystemAsync(userId, conversationId, $"{actor} đã thêm {string.Join(", ", addedNames)}", ct);
        await BroadcastMetaAsync(conversationId, ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<ConversationDetailDto> RemoveMemberAsync(Guid userId, Guid conversationId, Guid targetUserId, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        EnsureGroupManager(member);
        if (targetUserId == userId)
            throw Errors.Bad("GROUP", "Hãy dùng chức năng rời nhóm.");
        var target = await db.ConversationMembers.Include(m => m.User)
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.UserId == targetUserId && m.LeftAt == null, ct)
            ?? throw Errors.NotFound("Thành viên không còn trong nhóm.");
        if (target.Role == MemberRole.Owner)
            throw Errors.Forbidden("Không thể xóa nhóm trưởng.");
        if (target.Role == MemberRole.Admin && member.Role != MemberRole.Owner)
            throw Errors.Forbidden("Chỉ nhóm trưởng mới xóa được quản trị viên.");
        target.LeftAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var actor = await DisplayNameAsync(userId, ct);
        await messages.PostSystemAsync(userId, conversationId, $"{actor} đã xóa {target.User.DisplayName} khỏi nhóm", ct);
        await BroadcastMetaAsync(conversationId, ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task LeaveAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        if (member.Conversation.Type != ConversationType.Group)
            throw Errors.Bad("GROUP", "Không thể rời cuộc trò chuyện riêng.");
        var active = await db.ConversationMembers.Where(m => m.ConversationId == conversationId && m.LeftAt == null).ToListAsync(ct);
        if (member.Role == MemberRole.Owner && active.Count > 1)
            throw Errors.Bad("GROUP", "Hãy chuyển quyền nhóm trưởng trước khi rời nhóm.");
        member.LeftAt = DateTime.UtcNow;
        if (active.Count == 1)
        {
            member.Conversation.IsDeleted = true;
            member.Conversation.DeletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return;
        }
        await db.SaveChangesAsync(ct);
        var actor = await DisplayNameAsync(userId, ct);
        await messages.PostSystemAsync(userId, conversationId, $"{actor} đã rời nhóm", ct);
        await BroadcastMetaAsync(conversationId, ct);
    }

    public async Task<ConversationDetailDto> SetRoleAsync(Guid userId, Guid conversationId, Guid targetUserId, string role, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        if (member.Conversation.Type != ConversationType.Group || member.Role != MemberRole.Owner)
            throw Errors.Forbidden("Chỉ nhóm trưởng mới đổi được vai trò.");
        if (!Enum.TryParse<MemberRole>(role, true, out var next))
            throw Errors.Bad("ROLE", "Vai trò không hợp lệ.");
        var target = await db.ConversationMembers.Include(m => m.User)
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.UserId == targetUserId && m.LeftAt == null, ct)
            ?? throw Errors.NotFound("Không tìm thấy thành viên.");
        if (next == MemberRole.Owner)
        {
            member.Role = MemberRole.Admin;
            target.Role = MemberRole.Owner;
        }
        else
        {
            if (target.Role == MemberRole.Owner)
                throw Errors.Bad("ROLE", "Hãy chuyển quyền nhóm trưởng cho người khác.");
            target.Role = next;
        }
        await db.SaveChangesAsync(ct);
        var actor = await DisplayNameAsync(userId, ct);
        await messages.PostSystemAsync(userId, conversationId, $"{actor} đã đổi vai trò của {target.User.DisplayName} thành {RoleLabel(target.Role)}", ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<ConversationDetailDto> SetGroupNicknameAsync(Guid userId, Guid conversationId, Guid targetUserId, string? nickname, CancellationToken ct)
    {
        var member = await RequireMemberAsync(conversationId, userId, ct);
        if (member.Conversation.Type == ConversationType.Group)
            EnsureGroupManager(member);
        var target = await db.ConversationMembers.FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.UserId == targetUserId && m.LeftAt == null, ct)
            ?? throw Errors.NotFound("Không tìm thấy thành viên.");
        target.Nickname = TextRules.Clean(nickname, 80);
        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<ConversationDetailDto> UpdateSettingsAsync(Guid userId, Guid conversationId, UpdateConversationSettingsRequest request, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        if (request.BackgroundFileId != null)
        {
            var ok = await db.StoredFiles.AnyAsync(f => f.Id == request.BackgroundFileId && f.UploadedById == userId && f.Purpose == "background", ct);
            if (!ok)
                throw Errors.Bad("FILE", "Hình nền không hợp lệ.");
        }
        var settings = await db.ConversationSettings.FirstOrDefaultAsync(s => s.UserId == userId && s.ConversationId == conversationId, ct);
        if (settings == null)
        {
            settings = new ConversationSettings { UserId = userId, ConversationId = conversationId };
            db.ConversationSettings.Add(settings);
        }
        settings.SentBubbleColor = TextRules.Color(request.SentBubbleColor);
        settings.ReceivedBubbleColor = TextRules.Color(request.ReceivedBubbleColor);
        settings.BackgroundFileId = request.ClearBackground ? null : request.BackgroundFileId ?? settings.BackgroundFileId;
        settings.Draft = request.Draft == null ? null : TextRules.Clean(request.Draft, 5000);
        settings.IsMuted = request.IsMuted;
        settings.IsPinned = request.IsPinned;
        var membership = await db.ConversationMembers.FirstAsync(m => m.ConversationId == conversationId && m.UserId == userId && m.LeftAt == null, ct);
        membership.IsMuted = request.IsMuted;
        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<ConversationDetailDto> ResetAppearanceAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        var settings = await db.ConversationSettings.FirstOrDefaultAsync(s => s.UserId == userId && s.ConversationId == conversationId, ct);
        if (settings != null)
        {
            settings.SentBubbleColor = null;
            settings.ReceivedBubbleColor = null;
            settings.BackgroundFileId = null;
            await db.SaveChangesAsync(ct);
        }
        return await GetAsync(userId, conversationId, ct);
    }

    public async Task<List<MemberDto>> MembersAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        await RequireMemberAsync(conversationId, userId, ct);
        var members = await db.ConversationMembers.AsNoTracking().Include(m => m.User)
            .Where(m => m.ConversationId == conversationId && m.LeftAt == null)
            .OrderBy(m => m.Role).ThenBy(m => m.User.DisplayName)
            .ToListAsync(ct);
        var ids = members.Select(m => m.UserId).ToList();
        var nicks = await db.UserNicknames.AsNoTracking().Where(n => n.OwnerUserId == userId && ids.Contains(n.TargetUserId))
            .ToDictionaryAsync(n => n.TargetUserId, n => n.Nickname, ct);
        var online = await presence.OnlineUsersAsync();
        return members.Select(m => new MemberDto(
            m.UserId,
            m.User.DisplayName,
            m.Nickname,
            nicks.GetValueOrDefault(m.UserId),
            m.User.AvatarFileId,
            m.User.AvatarFileId == null ? null : urls.Sign(m.User.AvatarFileId.Value, userId),
            m.Role.ToString(),
            online.Contains(m.UserId),
            m.LastReadAt,
            m.User.LastSeenAt,
            m.IsMuted)).ToList();
    }

    private async Task BroadcastMetaAsync(Guid conversationId, CancellationToken ct)
    {
        var members = await db.ConversationMembers.AsNoTracking().Where(m => m.ConversationId == conversationId && m.LeftAt == null).Select(m => m.UserId).ToListAsync(ct);
        foreach (var memberId in members)
        {
            var dto = await MapOneAsync(memberId, conversationId, ct);
            if (dto != null)
                await messages.PublishConversationAsync(memberId, dto, ct);
        }
    }

    private async Task<List<ConversationDto>> MapManyAsync(Guid userId, List<MemberRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.ConversationId).ToList();
        var settings = await db.ConversationSettings.AsNoTracking().Where(s => s.UserId == userId && ids.Contains(s.ConversationId)).ToDictionaryAsync(s => s.ConversationId, ct);
        var directIds = rows.Where(r => r.Type == ConversationType.Direct).Select(r => r.ConversationId).ToList();
        var peers = await db.ConversationMembers.AsNoTracking().Include(m => m.User)
            .Where(m => directIds.Contains(m.ConversationId) && m.UserId != userId && m.LeftAt == null)
            .ToDictionaryAsync(m => m.ConversationId, ct);
        var nickIds = peers.Values.Select(p => p.UserId).ToList();
        var nicks = await db.UserNicknames.AsNoTracking().Where(n => n.OwnerUserId == userId && nickIds.Contains(n.TargetUserId))
            .ToDictionaryAsync(n => n.TargetUserId, n => n.Nickname, ct);
        var online = await presence.OnlineUsersAsync();
        var list = rows.Select(row => Build(userId, row, settings.GetValueOrDefault(row.ConversationId), peers.GetValueOrDefault(row.ConversationId), nicks, online)).ToList();
        return list.OrderByDescending(c => c.IsPinned).ThenByDescending(c => c.LastMessageAt ?? DateTime.MinValue).ToList();
    }

    private async Task<ConversationDto?> MapOneAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var row = await db.ConversationMembers.AsNoTracking()
            .Where(m => m.UserId == userId && m.ConversationId == conversationId && m.LeftAt == null && !m.Conversation.IsDeleted)
            .Select(m => new MemberRow(
                m.ConversationId, m.UnreadCount, m.IsMuted, m.Role, m.Conversation.Type, m.Conversation.Name,
                m.Conversation.AvatarFileId, m.Conversation.LastMessageAt, m.Conversation.LastMessagePreview,
                m.Conversation.Members.Count(x => x.LeftAt == null)))
            .FirstOrDefaultAsync(ct);
        if (row == null)
            return null;
        var mapped = await MapManyAsync(userId, [row], ct);
        return mapped.FirstOrDefault();
    }

    private ConversationDto Build(Guid userId, MemberRow row, ConversationSettings? settings, ConversationMember? peer, Dictionary<Guid, string> nicks, HashSet<Guid> online)
    {
        var isDirect = row.Type == ConversationType.Direct;
        var title = isDirect
            ? (peer == null ? "Cuộc trò chuyện" : nicks.GetValueOrDefault(peer.UserId) ?? peer.User.DisplayName)
            : (row.Name ?? "Nhóm");
        Guid? avatarId = isDirect ? peer?.User.AvatarFileId : row.AvatarFileId;
        return new ConversationDto(
            row.ConversationId,
            row.Type.ToString(),
            title,
            avatarId,
            avatarId == null ? null : urls.Sign(avatarId.Value, userId),
            row.LastMessagePreview,
            row.LastMessageAt,
            row.UnreadCount,
            settings?.IsMuted ?? row.IsMuted,
            settings?.IsPinned ?? false,
            isDirect ? peer?.UserId : null,
            isDirect && peer != null && online.Contains(peer.UserId),
            settings?.Draft,
            row.MemberCount,
            row.Role.ToString(),
            settings?.SentBubbleColor,
            settings?.ReceivedBubbleColor,
            settings?.BackgroundFileId,
            settings?.BackgroundFileId == null ? null : urls.Sign(settings.BackgroundFileId.Value, userId));
    }

    private async Task<ConversationMember> RequireMemberAsync(Guid conversationId, Guid userId, CancellationToken ct) =>
        await db.ConversationMembers.Include(m => m.Conversation)
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.UserId == userId && m.LeftAt == null && !m.Conversation.IsDeleted, ct)
        ?? throw Errors.Forbidden("Bạn không còn trong cuộc trò chuyện này.");

    private static void EnsureGroupManager(ConversationMember member)
    {
        if (member.Conversation.Type != ConversationType.Group)
            throw Errors.Bad("GROUP", "Thao tác này chỉ dành cho nhóm.");
        if (member.Role is not (MemberRole.Owner or MemberRole.Admin))
            throw Errors.Forbidden("Chỉ nhóm trưởng hoặc quản trị viên mới thực hiện được.");
    }

    private static ConversationMember Member(Guid conversationId, Guid userId, MemberRole role) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = conversationId,
        UserId = userId,
        Role = role,
        JoinedAt = DateTime.UtcNow
    };

    private static string DirectKey(Guid a, Guid b)
    {
        var left = a.CompareTo(b) < 0 ? a : b;
        var right = a.CompareTo(b) < 0 ? b : a;
        return $"{left:N}{right:N}";
    }

    private Task<string> DisplayNameAsync(Guid userId, CancellationToken ct) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.DisplayName).FirstAsync(ct);

    private static string RoleLabel(MemberRole role) => role switch
    {
        MemberRole.Owner => "nhóm trưởng",
        MemberRole.Admin => "quản trị viên",
        _ => "thành viên"
    };

    private sealed record MemberRow(
        Guid ConversationId,
        int UnreadCount,
        bool IsMuted,
        MemberRole Role,
        ConversationType Type,
        string? Name,
        Guid? AvatarFileId,
        DateTime? LastMessageAt,
        string? LastMessagePreview,
        int MemberCount);
}
