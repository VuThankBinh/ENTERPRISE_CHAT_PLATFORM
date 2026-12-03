using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Data;
using InternalConnect.Api.Domain;
using InternalConnect.Api.Security;
using InternalConnect.Api.Storage;

namespace InternalConnect.Api.Services;

public class FileAppService(AppDbContext db, IFileStorage storage, IConfiguration configuration, UrlSigner urls)
{
    public async Task<int> MaxUploadMbAsync(CancellationToken ct)
    {
        var hard = int.TryParse(configuration["MAX_UPLOAD_MB"], out var value) ? value : 25;
        hard = Math.Clamp(hard, 1, 200);
        var setting = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "uploads.maxMb", ct);
        if (setting != null && int.TryParse(setting.Value, out var soft))
            return Math.Clamp(Math.Min(soft, hard), 1, hard);
        return hard;
    }

    public async Task<StoredFileDto> UploadAsync(Guid userId, IFormFile file, string purpose, CancellationToken ct)
    {
        purpose = (purpose ?? "").Trim().ToLowerInvariant();
        if (purpose is not ("attachment" or "avatar" or "background" or "sticker" or "branding"))
            throw Errors.Bad("PURPOSE", "Mục đích tệp không hợp lệ.");
        if (file == null || file.Length <= 0)
            throw Errors.Bad("FILE", "Tệp trống.");
        var max = await MaxUploadMbAsync(ct) * 1024L * 1024L;
        if (file.Length > max)
            throw Errors.Bad("FILE_TOO_LARGE", $"Tệp vượt quá giới hạn {max / 1024 / 1024} MB.");

        await using var stream = file.OpenReadStream();
        var header = new byte[32];
        var read = await stream.ReadAsync(header.AsMemory(0, header.Length), ct);
        if (stream.CanSeek)
            stream.Position = 0;
        var (extension, contentType) = FileRules.Validate(file.FileName, file.ContentType, header.AsSpan(0, read), purpose);
        var stored = new StoredFile
        {
            Id = Guid.CreateVersion7(),
            StorageKey = $"{purpose}/{Guid.CreateVersion7():N}{extension}",
            OriginalName = FileRules.SafeDisplayName(file.FileName),
            ContentType = contentType,
            Size = file.Length,
            UploadedById = userId,
            Purpose = purpose,
            IsPublic = purpose == "branding"
        };
        if (stream.CanSeek)
            await storage.PutAsync(stored.StorageKey, stream, contentType, ct);
        else
        {
            await using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            await storage.PutAsync(stored.StorageKey, buffer, contentType, ct);
        }
        db.StoredFiles.Add(stored);
        await db.SaveChangesAsync(ct);
        return ToDto(stored, userId);
    }

    public async Task<StoredFile> RequireOwnedAsync(Guid userId, Guid fileId, string purpose, CancellationToken ct)
    {
        var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId, ct) ?? throw Errors.NotFound("Không tìm thấy tệp.");
        if (file.UploadedById != userId || file.Purpose != purpose)
            throw Errors.Forbidden("Bạn không thể dùng tệp này.");
        return file;
    }

    public async Task EnsureCanReadAsync(Guid fileId, Guid userId, CancellationToken ct)
    {
        var file = await db.StoredFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fileId, ct) ?? throw Errors.NotFound("Không tìm thấy tệp.");
        var userOk = await db.Users.AnyAsync(u => u.Id == userId && !u.IsDeleted && !u.IsLocked, ct);
        if (!userOk)
            throw Errors.Forbidden();
        if (file.IsPublic || file.Purpose == "branding")
            return;
        if (file.Purpose is "avatar" or "sticker")
            return;
        if (file.Purpose == "background")
        {
            if (file.UploadedById != userId)
                throw Errors.Forbidden();
            return;
        }

        var links = await db.MessageAttachments.AsNoTracking()
            .Where(a => a.StoredFileId == fileId)
            .Select(a => new { a.Message.ConversationId, a.Message.IsUnsent })
            .ToListAsync(ct);
        if (links.Count == 0)
        {
            if (file.UploadedById != userId)
                throw Errors.Forbidden();
            return;
        }

        var conversationIds = links.Where(l => !l.IsUnsent).Select(l => l.ConversationId).Distinct().ToList();
        var allowed = await db.ConversationMembers.AnyAsync(m => conversationIds.Contains(m.ConversationId) && m.UserId == userId && m.LeftAt == null, ct);
        if (!allowed)
            throw Errors.Forbidden("Bạn không có quyền xem tệp này.");
    }

    public async Task<(StoredFile File, FileRead Read)> OpenAsync(Guid fileId, Guid userId, long? start, long? end, CancellationToken ct)
    {
        await EnsureCanReadAsync(fileId, userId, ct);
        var file = await db.StoredFiles.AsNoTracking().FirstAsync(f => f.Id == fileId, ct);
        var read = await storage.OpenAsync(file.StorageKey, start, end, ct);
        return (file, read);
    }

    public async Task<StoredFile?> PublicBrandingAsync(Guid fileId, CancellationToken ct)
    {
        var file = await db.StoredFiles.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fileId && f.IsPublic && f.Purpose == "branding", ct);
        return file;
    }

    public StoredFileDto ToDto(StoredFile file, Guid viewerId) =>
        new(file.Id, file.OriginalName, file.ContentType, file.Size, file.IsPublic ? $"/api/public/files/{file.Id}" : urls.Sign(file.Id, viewerId));

    public string? Sign(Guid? fileId, Guid viewerId) => fileId == null ? null : urls.Sign(fileId.Value, viewerId);
}
