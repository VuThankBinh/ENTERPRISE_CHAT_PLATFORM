using InternalConnect.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace InternalConnect.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<NotificationSettings> NotificationSettings => Set<NotificationSettings>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMember> ConversationMembers => Set<ConversationMember>();
    public DbSet<ConversationSettings> ConversationSettings => Set<ConversationSettings>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();
    public DbSet<MessageAttachment> MessageAttachments => Set<MessageAttachment>();
    public DbSet<MessageReaction> MessageReactions => Set<MessageReaction>();
    public DbSet<MessageRead> MessageReads => Set<MessageRead>();
    public DbSet<MessageMention> MessageMentions => Set<MessageMention>();
    public DbSet<MessagePin> MessagePins => Set<MessagePin>();
    public DbSet<MessageFavorite> MessageFavorites => Set<MessageFavorite>();
    public DbSet<MessageHide> MessageHides => Set<MessageHide>();
    public DbSet<UserNickname> UserNicknames => Set<UserNickname>();
    public DbSet<StickerPack> StickerPacks => Set<StickerPack>();
    public DbSet<Sticker> Stickers => Set<Sticker>();
    public DbSet<UserFavoriteSticker> UserFavoriteStickers => Set<UserFavoriteSticker>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<SystemTheme> SystemThemes => Set<SystemTheme>();
    public DbSet<SystemMenuItem> SystemMenuItems => Set<SystemMenuItem>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Poll> Polls => Set<Poll>();
    public DbSet<PollOption> PollOptions => Set<PollOption>();
    public DbSet<PollVote> PollVotes => Set<PollVote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.UserName).IsUnique();
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(32);
            e.HasOne(x => x.Profile).WithOne(x => x.User).HasForeignKey<UserProfile>(x => x.UserId);
            e.HasOne(x => x.Settings).WithOne(x => x.User).HasForeignKey<UserSettings>(x => x.UserId);
            e.HasOne(x => x.NotificationSettings).WithOne(x => x.User).HasForeignKey<NotificationSettings>(x => x.UserId);
        });

        modelBuilder.Entity<UserProfile>(e => e.HasIndex(x => x.UserId).IsUnique());
        modelBuilder.Entity<UserSettings>(e => e.HasIndex(x => x.UserId).IsUnique());
        modelBuilder.Entity<NotificationSettings>(e => e.HasIndex(x => x.UserId).IsUnique());

        modelBuilder.Entity<UserSession>(e =>
        {
            e.HasIndex(x => x.RefreshTokenHash);
            e.HasIndex(x => new { x.UserId, x.ExpiresAt });
        });

        modelBuilder.Entity<Conversation>(e =>
        {
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            e.HasIndex(x => x.DirectKey).IsUnique();
            e.HasIndex(x => x.LastMessageAt);
        });

        modelBuilder.Entity<ConversationMember>(e =>
        {
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(32);
            e.HasIndex(x => new { x.ConversationId, x.UserId }).IsUnique();
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<ConversationSettings>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.ConversationId }).IsUnique();
        });

        modelBuilder.Entity<Message>(e =>
        {
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            e.HasIndex(x => new { x.ConversationId, x.CreatedAt });
            e.HasIndex(x => new { x.ConversationId, x.SenderId, x.ClientMessageId }).IsUnique();
            e.HasOne(x => x.ReplyToMessage).WithMany().HasForeignKey(x => x.ReplyToMessageId);
        });

        modelBuilder.Entity<StoredFile>(e =>
        {
            e.HasIndex(x => x.StorageKey).IsUnique();
            e.HasIndex(x => x.UploadedById);
            e.HasIndex(x => x.Purpose);
        });

        modelBuilder.Entity<MessageAttachment>(e => e.HasIndex(x => x.MessageId));
        modelBuilder.Entity<MessageReaction>(e => e.HasIndex(x => new { x.MessageId, x.UserId, x.Emoji }).IsUnique());
        modelBuilder.Entity<MessageRead>(e => e.HasIndex(x => new { x.MessageId, x.UserId }).IsUnique());
        modelBuilder.Entity<MessageMention>(e => e.HasIndex(x => x.MessageId));
        modelBuilder.Entity<MessagePin>(e =>
        {
            e.HasIndex(x => x.MessageId).IsUnique();
            e.HasIndex(x => x.ConversationId);
        });
        modelBuilder.Entity<MessageFavorite>(e => e.HasIndex(x => new { x.MessageId, x.UserId }).IsUnique());
        modelBuilder.Entity<MessageHide>(e => e.HasIndex(x => new { x.MessageId, x.UserId }).IsUnique());
        modelBuilder.Entity<UserNickname>(e => e.HasIndex(x => new { x.OwnerUserId, x.TargetUserId }).IsUnique());
        modelBuilder.Entity<Sticker>(e => e.HasIndex(x => x.PackId));
        modelBuilder.Entity<UserFavoriteSticker>(e => e.HasIndex(x => new { x.UserId, x.StickerId }).IsUnique());
        modelBuilder.Entity<UserNotification>(e => e.HasIndex(x => new { x.UserId, x.CreatedAt }));
        modelBuilder.Entity<PushSubscription>(e => e.HasIndex(x => x.Endpoint).IsUnique());
        modelBuilder.Entity<SystemSetting>(e => e.HasKey(x => x.Key));
        modelBuilder.Entity<SystemMenuItem>(e => e.HasIndex(x => x.Key).IsUnique());
        modelBuilder.Entity<AuditLog>(e => e.HasIndex(x => x.CreatedAt));
        modelBuilder.Entity<Poll>(e => e.HasIndex(x => x.MessageId).IsUnique());
        modelBuilder.Entity<PollOption>(e => e.HasIndex(x => x.PollId));
        modelBuilder.Entity<PollVote>(e => e.HasIndex(x => new { x.PollOptionId, x.UserId }).IsUnique());

        foreach (var foreignKey in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            foreignKey.DeleteBehavior = DeleteBehavior.Restrict;

        modelBuilder.Entity<PollOption>().HasOne(x => x.Poll).WithMany(x => x.Options).HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<PollVote>().HasOne<PollOption>().WithMany(x => x.Votes).HasForeignKey(x => x.PollOptionId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Sticker>().HasOne(x => x.Pack).WithMany(x => x.Stickers).HasForeignKey(x => x.PackId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<MessageAttachment>().HasOne(x => x.Message).WithMany(x => x.Attachments).HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<MessageReaction>().HasOne<Message>().WithMany(x => x.Reactions).HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<MessageMention>().HasOne<Message>().WithMany(x => x.Mentions).HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            foreach (var property in entry.Properties)
            {
                if (property.CurrentValue is DateTime date && date.Kind != DateTimeKind.Utc)
                    property.CurrentValue = date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : DateTime.SpecifyKind(date, DateTimeKind.Utc);
            }

            if (entry.State == EntityState.Added)
            {
                var id = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "Id" && p.Metadata.ClrType == typeof(Guid));
                if (id?.CurrentValue is Guid guid && guid == Guid.Empty)
                    id.CurrentValue = Guid.CreateVersion7();

                SetIfExists(entry, "CreatedAt", now, onlyIfDefault: true);
                SetIfExists(entry, "UpdatedAt", now, onlyIfDefault: false);
            }
            else if (entry.State == EntityState.Modified)
            {
                SetIfExists(entry, "UpdatedAt", now, onlyIfDefault: false);
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }

    private static void SetIfExists(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, string name, DateTime value, bool onlyIfDefault)
    {
        var property = entry.Properties.FirstOrDefault(p => p.Metadata.Name == name && p.Metadata.ClrType == typeof(DateTime));
        if (property == null)
            return;
        if (onlyIfDefault && property.CurrentValue is DateTime current && current != default)
            return;
        property.CurrentValue = value;
    }
}

public class AppDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=internal_connect;Username=internal;Password=internal")
            .UseSnakeCaseNamingConvention()
            .Options;
        return new AppDbContext(options);
    }
}
