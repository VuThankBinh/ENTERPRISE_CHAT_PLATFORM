namespace InternalConnect.Api.Contracts;

public record UserDto(
    Guid Id,
    string Email,
    string DisplayName,
    string Role,
    Guid? AvatarFileId,
    string? AvatarUrl,
    string? Phone,
    string? Department,
    string? JobTitle,
    string? Bio,
    bool IsLocked,
    bool MustChangePassword,
    DateTime? LastSeenAt,
    bool IsOnline,
    string? Nickname);

public record UserSettingsDto(
    string Theme,
    string? PrimaryColor,
    string? SentBubbleColor,
    string? ReceivedBubbleColor,
    string Language);

public record NotificationSettingsDto(
    bool SystemEnabled,
    bool SoundEnabled,
    string SoundId,
    double Volume,
    bool DesktopEnabled,
    bool PreviewEnabled,
    bool DoNotDisturb,
    DateTime? DoNotDisturbUntil);

public record MeDto(UserDto User, UserSettingsDto Settings, NotificationSettingsDto Notifications);

public record AuthResponse(string AccessToken, DateTime AccessExpiresAt, MeDto Me);

public record SessionDto(Guid Id, string? UserAgent, string? IpAddress, DateTime CreatedAt, DateTime ExpiresAt, bool IsCurrent, bool IsRevoked);

public record PublicBrandingDto(
    string SystemName,
    string PrimaryColor,
    string SecondaryColor,
    string? LogoUrl,
    string? FaviconUrl,
    string? AppIconUrl,
    string? LoginLogoUrl,
    string NotificationIcon,
    string IconSet);

public record MenuItemDto(
    Guid Id,
    string Key,
    string Label,
    string IconName,
    string IconSet,
    string Route,
    int SortOrder,
    bool IsVisible,
    bool RequiresAdmin);

public record ConversationDto(
    Guid Id,
    string Type,
    string Title,
    Guid? AvatarFileId,
    string? AvatarUrl,
    string? LastMessagePreview,
    DateTime? LastMessageAt,
    int UnreadCount,
    bool IsMuted,
    bool IsPinned,
    Guid? PeerUserId,
    bool PeerOnline,
    string? Draft,
    int MemberCount,
    string MyRole,
    string? SentBubbleColor,
    string? ReceivedBubbleColor,
    Guid? BackgroundFileId,
    string? BackgroundUrl);

public record MemberDto(
    Guid UserId,
    string DisplayName,
    string? GroupNickname,
    string? PrivateNickname,
    Guid? AvatarFileId,
    string? AvatarUrl,
    string Role,
    bool IsOnline,
    DateTime? LastReadAt,
    DateTime? LastSeenAt,
    bool IsMuted);

public record ConversationDetailDto(ConversationDto Conversation, List<MemberDto> Members);

public record AttachmentDto(Guid Id, Guid FileId, string Name, string ContentType, long Size, string Url);

public record ReactionDto(string Emoji, int Count, bool ReactedByMe, List<Guid> UserIds);

public record MentionDto(Guid? UserId, bool IsAll, string Label);

public record ReplyDto(Guid Id, string SenderName, string Type, string? Content, bool IsUnsent);

public record PollOptionDto(Guid Id, string Text, int Votes, bool VotedByMe);

public record PollDto(Guid Id, string Question, bool AllowMultiple, List<PollOptionDto> Options, int TotalVoters);

public record StickerBriefDto(Guid Id, string Url, string? Emoji);

public record MessageDto(
    Guid Id,
    Guid ConversationId,
    Guid SenderId,
    string SenderName,
    Guid? SenderAvatarFileId,
    string? SenderAvatarUrl,
    string? SenderGroupNickname,
    string Type,
    string? Content,
    DateTime CreatedAt,
    bool IsEdited,
    DateTime? EditedAt,
    bool IsUnsent,
    Guid? ReplyToMessageId,
    ReplyDto? ReplyTo,
    bool IsForwarded,
    string? ClientMessageId,
    List<AttachmentDto> Attachments,
    List<ReactionDto> Reactions,
    List<MentionDto> Mentions,
    int ReadCount,
    bool IsPinned,
    bool IsFavorite,
    StickerBriefDto? Sticker,
    string? GifUrl,
    string? GifPreviewUrl,
    PollDto? Poll);

public record MessagesPageDto(List<MessageDto> Items, bool HasMore);

public record ReaderDto(Guid UserId, string DisplayName, Guid? AvatarFileId, string? AvatarUrl, DateTime ReadAt);

public record StoredFileDto(Guid Id, string Name, string ContentType, long Size, string Url);

public record StickerPackDto(Guid Id, string Name, bool IsPublic, bool IsMine, string? CoverUrl, List<StickerBriefDto> Stickers);

public record GifItemDto(string Id, string Url, string PreviewUrl, string? Description);

public record NotificationDto(Guid Id, string Type, string Title, string Body, Guid? ConversationId, Guid? MessageId, bool IsRead, DateTime CreatedAt);

public record AdminStatsDto(int TotalUsers, int OnlineUsers, long TotalMessages, int TotalGroups, long StorageBytes, List<DayCountDto> MessagesLast7Days);

public record DayCountDto(DateTime Day, int Count);

public record AdminUserDto(Guid Id, string Email, string DisplayName, string Role, bool IsLocked, bool IsDeleted, string? Department, string? JobTitle, DateTime CreatedAt, DateTime? LastSeenAt, bool IsOnline);

public record AdminGroupDto(Guid Id, string? Name, int MemberCount, long MessageCount, DateTime CreatedAt, DateTime? LastMessageAt);

public record AdminFileDto(Guid Id, string Name, string ContentType, long Size, string Purpose, string UploadedBy, DateTime CreatedAt);

public record StorageSummaryDto(long TotalBytes, int FileCount, int MaxUploadMb, List<PurposeUsageDto> ByPurpose);

public record PurposeUsageDto(string Purpose, int Count, long Bytes);

public record AuditDto(Guid Id, Guid? UserId, string? Actor, string Action, string? EntityType, string? EntityId, string? Details, string? IpAddress, DateTime CreatedAt);

public record PageDto<T>(List<T> Items, int Total, int Page, int PageSize);

public record LoginRequest(string Email, string Password);
public record RefreshRequest(string? Unused);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record UpdateProfileRequest(string DisplayName, string? Phone, string? Department, string? JobTitle, string? Bio);
public record UpdateUserSettingsRequest(string Theme, string? PrimaryColor, string? SentBubbleColor, string? ReceivedBubbleColor);
public record UpdateNotificationSettingsRequest(bool SystemEnabled, bool SoundEnabled, string SoundId, double Volume, bool DesktopEnabled, bool PreviewEnabled, bool DoNotDisturb, DateTime? DoNotDisturbUntil);
public record CreateDirectRequest(Guid UserId);
public record CreateGroupRequest(string Name, List<Guid> MemberIds);
public record RenameConversationRequest(string Name);
public record AddMembersRequest(List<Guid> UserIds);
public record SetRoleRequest(string Role);
public record SetNicknameRequest(string? Nickname);
public record UpdateConversationSettingsRequest(string? SentBubbleColor, string? ReceivedBubbleColor, Guid? BackgroundFileId, bool ClearBackground, bool IsMuted, string? Draft, bool IsPinned);
public record MarkReadRequest(Guid? MessageId);
public record SendMessageRequest(
    string? ClientMessageId,
    string Type,
    string? Content,
    Guid? ReplyToMessageId,
    List<Guid>? AttachmentIds,
    Guid? StickerId,
    string? GifUrl,
    string? GifPreviewUrl,
    List<Guid>? MentionUserIds,
    bool MentionAll,
    PollCreateRequest? Poll);
public record PollCreateRequest(string Question, List<string> Options, bool AllowMultiple);
public record EditMessageRequest(string Content, List<Guid>? MentionUserIds, bool MentionAll);
public record ForwardRequest(List<Guid> ConversationIds);
public record ReactionRequest(string Emoji);
public record VoteRequest(List<Guid> OptionIds);
public record CreateUserRequest(string Email, string DisplayName, string Password, string Role, string? Department, string? JobTitle);
public record LockUserRequest(bool Locked);
public record SetUserRoleRequest(string Role);
public record UpdateAppearanceRequest(string SystemName, string PrimaryColor, string SecondaryColor, string NotificationIcon, string IconSet);
public record MenuItemUpdate(Guid Id, string Label, string IconName, int SortOrder, bool IsVisible);
public record UpdateMenuRequest(List<MenuItemUpdate> Items);
public record CreatePackRequest(string Name);
public record PushSubscribeRequest(string Endpoint, string P256dh, string Auth);
public record PushUnsubscribeRequest(string Endpoint);
public record NicknameUpsertRequest(string Nickname);
