using System.ComponentModel.DataAnnotations;

namespace InternalConnect.Api.Domain;

public abstract class AuditedEntity
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class User : AuditedEntity
{
    [MaxLength(256)]
    public string Email { get; set; } = "";

    [MaxLength(64)]
    public string UserName { get; set; } = "";

    [MaxLength(200)]
    public string PasswordHash { get; set; } = "";

    [MaxLength(120)]
    public string DisplayName { get; set; } = "";

    public Guid? AvatarFileId { get; set; }
    public UserRole Role { get; set; } = UserRole.User;
    public bool IsLocked { get; set; }
    public bool IsDeleted { get; set; }
    public bool MustChangePassword { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public UserProfile? Profile { get; set; }
    public UserSettings? Settings { get; set; }
    public NotificationSettings? NotificationSettings { get; set; }
}

public class UserProfile : AuditedEntity
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    [MaxLength(32)]
    public string? Phone { get; set; }

    [MaxLength(120)]
    public string? Department { get; set; }

    [MaxLength(120)]
    public string? JobTitle { get; set; }

    [MaxLength(500)]
    public string? Bio { get; set; }
}

public class UserSettings : AuditedEntity
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    [MaxLength(16)]
    public string Theme { get; set; } = "light";

    [MaxLength(16)]
    public string? PrimaryColor { get; set; }

    [MaxLength(16)]
    public string? SentBubbleColor { get; set; }

    [MaxLength(16)]
    public string? ReceivedBubbleColor { get; set; }

    [MaxLength(8)]
    public string Language { get; set; } = "vi";
}

public class NotificationSettings : AuditedEntity
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public bool SystemEnabled { get; set; } = true;
    public bool SoundEnabled { get; set; } = true;

    [MaxLength(32)]
    public string SoundId { get; set; } = "ting";

    public double Volume { get; set; } = 0.7;
    public bool DesktopEnabled { get; set; } = true;
    public bool PreviewEnabled { get; set; } = true;
    public bool DoNotDisturb { get; set; }
    public DateTime? DoNotDisturbUntil { get; set; }
}

public class UserSession : AuditedEntity
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    [MaxLength(128)]
    public string RefreshTokenHash { get; set; } = "";

    [MaxLength(512)]
    public string? UserAgent { get; set; }

    [MaxLength(64)]
    public string? IpAddress { get; set; }

    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public class Conversation : AuditedEntity
{
    public ConversationType Type { get; set; }

    [MaxLength(120)]
    public string? Name { get; set; }

    public Guid? AvatarFileId { get; set; }
    public Guid CreatedById { get; set; }

    [MaxLength(80)]
    public string? DirectKey { get; set; }

    public DateTime? LastMessageAt { get; set; }

    [MaxLength(200)]
    public string? LastMessagePreview { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public ICollection<ConversationMember> Members { get; set; } = new List<ConversationMember>();
}

public class ConversationMember : AuditedEntity
{
    public Guid ConversationId { get; set; }
    public Conversation Conversation { get; set; } = null!;
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public MemberRole Role { get; set; } = MemberRole.Member;

    [MaxLength(80)]
    public string? Nickname { get; set; }

    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }
    public bool IsMuted { get; set; }
    public Guid? LastReadMessageId { get; set; }
    public DateTime? LastReadAt { get; set; }
    public int UnreadCount { get; set; }
}

public class ConversationSettings : AuditedEntity
{
    public Guid UserId { get; set; }
    public Guid ConversationId { get; set; }

    [MaxLength(16)]
    public string? SentBubbleColor { get; set; }

    [MaxLength(16)]
    public string? ReceivedBubbleColor { get; set; }

    public Guid? BackgroundFileId { get; set; }

    [MaxLength(5000)]
    public string? Draft { get; set; }

    public bool IsMuted { get; set; }
    public bool IsPinned { get; set; }
}

public class Message : AuditedEntity
{
    public Guid ConversationId { get; set; }
    public Conversation Conversation { get; set; } = null!;
    public Guid SenderId { get; set; }
    public User Sender { get; set; } = null!;
    public MessageType Type { get; set; }

    [MaxLength(5000)]
    public string? Content { get; set; }

    public Guid? ReplyToMessageId { get; set; }
    public Message? ReplyToMessage { get; set; }
    public Guid? ForwardedFromMessageId { get; set; }
    public bool IsEdited { get; set; }
    public DateTime? EditedAt { get; set; }
    public bool IsUnsent { get; set; }
    public DateTime? UnsentAt { get; set; }

    [MaxLength(64)]
    public string? ClientMessageId { get; set; }

    public Guid? StickerId { get; set; }

    [MaxLength(1000)]
    public string? GifUrl { get; set; }

    [MaxLength(1000)]
    public string? GifPreviewUrl { get; set; }

    public ICollection<MessageAttachment> Attachments { get; set; } = new List<MessageAttachment>();
    public ICollection<MessageReaction> Reactions { get; set; } = new List<MessageReaction>();
    public ICollection<MessageMention> Mentions { get; set; } = new List<MessageMention>();
}

public class StoredFile : AuditedEntity
{
    [MaxLength(300)]
    public string StorageKey { get; set; } = "";

    [MaxLength(260)]
    public string OriginalName { get; set; } = "";

    [MaxLength(160)]
    public string ContentType { get; set; } = "";

    public long Size { get; set; }
    public Guid UploadedById { get; set; }

    [MaxLength(32)]
    public string Purpose { get; set; } = "";

    public bool IsPublic { get; set; }
}

public class MessageAttachment : AuditedEntity
{
    public Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;
    public Guid StoredFileId { get; set; }
    public StoredFile StoredFile { get; set; } = null!;
}

public class MessageReaction : AuditedEntity
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }

    [MaxLength(16)]
    public string Emoji { get; set; } = "";
}

public class MessageRead : AuditedEntity
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
    public DateTime ReadAt { get; set; }
}

public class MessageMention : AuditedEntity
{
    public Guid MessageId { get; set; }
    public Guid? UserId { get; set; }
    public bool IsAll { get; set; }
}

public class MessagePin : AuditedEntity
{
    public Guid MessageId { get; set; }
    public Guid ConversationId { get; set; }
    public Guid PinnedById { get; set; }
}

public class MessageFavorite : AuditedEntity
{
    public Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;
    public Guid UserId { get; set; }
}

public class MessageHide : AuditedEntity
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
}

public class UserNickname : AuditedEntity
{
    public Guid OwnerUserId { get; set; }
    public Guid TargetUserId { get; set; }

    [MaxLength(80)]
    public string Nickname { get; set; } = "";
}

public class StickerPack : AuditedEntity
{
    [MaxLength(80)]
    public string Name { get; set; } = "";

    public Guid? OwnerUserId { get; set; }
    public bool IsPublic { get; set; }
    public Guid? CoverFileId { get; set; }
    public ICollection<Sticker> Stickers { get; set; } = new List<Sticker>();
}

public class Sticker : AuditedEntity
{
    public Guid PackId { get; set; }
    public StickerPack Pack { get; set; } = null!;
    public Guid FileId { get; set; }

    [MaxLength(16)]
    public string? Emoji { get; set; }
}

public class UserFavoriteSticker : AuditedEntity
{
    public Guid UserId { get; set; }
    public Guid StickerId { get; set; }
}

public class UserNotification : AuditedEntity
{
    public Guid UserId { get; set; }

    [MaxLength(32)]
    public string Type { get; set; } = "";

    [MaxLength(160)]
    public string Title { get; set; } = "";

    [MaxLength(240)]
    public string Body { get; set; } = "";

    public Guid? ConversationId { get; set; }
    public Guid? MessageId { get; set; }
    public bool IsRead { get; set; }
}

public class PushSubscription : AuditedEntity
{
    public Guid UserId { get; set; }

    [MaxLength(800)]
    public string Endpoint { get; set; } = "";

    [MaxLength(200)]
    public string P256dh { get; set; } = "";

    [MaxLength(80)]
    public string Auth { get; set; } = "";
}

public class SystemSetting
{
    [MaxLength(128)]
    public string Key { get; set; } = "";

    [MaxLength(4000)]
    public string? Value { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class SystemTheme : AuditedEntity
{
    [MaxLength(80)]
    public string Name { get; set; } = "Mặc định";

    [MaxLength(16)]
    public string PrimaryColor { get; set; } = "#0084FF";

    [MaxLength(16)]
    public string SecondaryColor { get; set; } = "#E4E6EB";

    public bool IsActive { get; set; }
}

public class SystemMenuItem : AuditedEntity
{
    [MaxLength(40)]
    public string Key { get; set; } = "";

    [MaxLength(80)]
    public string Label { get; set; } = "";

    [MaxLength(64)]
    public string IconName { get; set; } = "Circle";

    [MaxLength(32)]
    public string IconSet { get; set; } = "lucide";

    [MaxLength(120)]
    public string Route { get; set; } = "/";

    public int SortOrder { get; set; }
    public bool IsVisible { get; set; } = true;
    public bool RequiresAdmin { get; set; }
}

public class AuditLog
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }

    [MaxLength(80)]
    public string Action { get; set; } = "";

    [MaxLength(80)]
    public string? EntityType { get; set; }

    [MaxLength(80)]
    public string? EntityId { get; set; }

    [MaxLength(2000)]
    public string? Details { get; set; }

    [MaxLength(64)]
    public string? IpAddress { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class Poll : AuditedEntity
{
    public Guid MessageId { get; set; }

    [MaxLength(300)]
    public string Question { get; set; } = "";

    public bool AllowMultiple { get; set; }
    public ICollection<PollOption> Options { get; set; } = new List<PollOption>();
}

public class PollOption : AuditedEntity
{
    public Guid PollId { get; set; }
    public Poll Poll { get; set; } = null!;

    [MaxLength(200)]
    public string Text { get; set; } = "";

    public int SortOrder { get; set; }
    public ICollection<PollVote> Votes { get; set; } = new List<PollVote>();
}

public class PollVote : AuditedEntity
{
    public Guid PollOptionId { get; set; }
    public Guid UserId { get; set; }
}
