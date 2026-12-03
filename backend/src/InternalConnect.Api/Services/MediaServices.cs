using System.Text.Json;
using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Data;
using InternalConnect.Api.Security;

namespace InternalConnect.Api.Services;

public class StickerService(AppDbContext db, UrlSigner urls)
{
    public async Task<List<StickerPackDto>> PacksAsync(Guid userId, CancellationToken ct)
    {
        var packs = await db.StickerPacks.AsNoTracking().Include(p => p.Stickers)
            .Where(p => p.IsPublic || p.OwnerUserId == userId)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);
        return await MapPacksAsync(packs, userId, ct);
    }

    public async Task<StickerPackDto> CreatePackAsync(Guid userId, string name, CancellationToken ct)
    {
        var pack = new StickerPack
        {
            Name = TextRules.Required(name, 80, "Tên bộ sticker không được để trống."),
            OwnerUserId = userId,
            IsPublic = true
        };
        db.StickerPacks.Add(pack);
        await db.SaveChangesAsync(ct);
        return new StickerPackDto(pack.Id, pack.Name, true, true, null, []);
    }

    public async Task<StickerBriefDto> AddAsync(Guid userId, Guid packId, Guid fileId, bool isAdmin, CancellationToken ct)
    {
        var pack = await db.StickerPacks.FirstOrDefaultAsync(p => p.Id == packId, ct) ?? throw Errors.NotFound("Không tìm thấy bộ sticker.");
        var canEdit = pack.OwnerUserId == userId || (pack.OwnerUserId == null && isAdmin);
        if (!canEdit)
            throw Errors.Forbidden("Bạn không thêm được sticker vào bộ này.");
        var file = await db.StoredFiles.FirstOrDefaultAsync(f => f.Id == fileId && f.UploadedById == userId && f.Purpose == "sticker", ct)
            ?? throw Errors.Bad("FILE", "Ảnh sticker không hợp lệ.");
        var sticker = new Sticker { PackId = pack.Id, FileId = file.Id };
        pack.CoverFileId ??= file.Id;
        db.Stickers.Add(sticker);
        await db.SaveChangesAsync(ct);
        return new StickerBriefDto(sticker.Id, urls.Sign(file.Id, userId), sticker.Emoji);
    }

    public async Task FavoriteAsync(Guid userId, Guid stickerId, bool favorite, CancellationToken ct)
    {
        var visible = await db.Stickers.AnyAsync(s => s.Id == stickerId && (s.Pack.IsPublic || s.Pack.OwnerUserId == userId), ct);
        if (!visible)
            throw Errors.NotFound("Không tìm thấy sticker.");
        var row = await db.UserFavoriteStickers.FirstOrDefaultAsync(f => f.UserId == userId && f.StickerId == stickerId, ct);
        if (favorite && row == null)
            db.UserFavoriteStickers.Add(new UserFavoriteSticker { UserId = userId, StickerId = stickerId });
        else if (!favorite && row != null)
            db.UserFavoriteStickers.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<StickerBriefDto>> FavoritesAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.UserFavoriteStickers.AsNoTracking().Where(f => f.UserId == userId).Select(f => f.StickerId).ToListAsync(ct);
        var stickers = await db.Stickers.AsNoTracking().Where(s => rows.Contains(s.Id)).ToListAsync(ct);
        var files = await db.StoredFiles.AsNoTracking().Where(f => stickers.Select(s => s.FileId).Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        return stickers.Select(s => new StickerBriefDto(s.Id, files.TryGetValue(s.FileId, out var file) ? urls.Sign(file.Id, userId) : "", s.Emoji)).ToList();
    }

    private async Task<List<StickerPackDto>> MapPacksAsync(List<StickerPack> packs, Guid userId, CancellationToken ct)
    {
        var fileIds = packs.SelectMany(p => p.Stickers.Select(s => s.FileId)).Concat(packs.Where(p => p.CoverFileId != null).Select(p => p.CoverFileId!.Value)).Distinct().ToList();
        var files = await db.StoredFiles.AsNoTracking().Where(f => fileIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        return packs.Select(p => new StickerPackDto(
            p.Id,
            p.Name,
            p.IsPublic,
            p.OwnerUserId == userId,
            p.CoverFileId != null && files.ContainsKey(p.CoverFileId.Value) ? urls.Sign(p.CoverFileId.Value, userId) : null,
            p.Stickers.OrderBy(s => s.CreatedAt).Select(s => new StickerBriefDto(s.Id, files.ContainsKey(s.FileId) ? urls.Sign(s.FileId, userId) : "", s.Emoji)).ToList())).ToList();
    }
}

public class GifService(IHttpClientFactory httpFactory, IConfiguration configuration)
{
    public Task<List<GifItemDto>> SearchAsync(string? query, CancellationToken ct) =>
        FetchAsync(string.IsNullOrWhiteSpace(query) ? "featured" : "search", query, ct);

    private async Task<List<GifItemDto>> FetchAsync(string mode, string? query, CancellationToken ct)
    {
        var key = configuration["TENOR_API_KEY"];
        if (string.IsNullOrWhiteSpace(key))
            throw new AppException(503, "GIF_NOT_CONFIGURED", "GIF chưa sẵn sàng. Quản trị viên cần cấu hình TENOR_API_KEY.");
        var path = mode == "featured"
            ? $"https://tenor.googleapis.com/v2/featured?key={Uri.EscapeDataString(key)}&limit=24&media_filter=gif,tinygif"
            : $"https://tenor.googleapis.com/v2/search?q={Uri.EscapeDataString(query ?? "")}&key={Uri.EscapeDataString(key)}&limit=24&media_filter=gif,tinygif";
        var client = httpFactory.CreateClient("tenor");
        using var response = await client.GetAsync(path, ct);
        if (!response.IsSuccessStatusCode)
            throw Errors.Bad("GIF", "Không tìm được GIF từ Tenor.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var list = new List<GifItemDto>();
        if (!doc.RootElement.TryGetProperty("results", out var results))
            return list;
        foreach (var item in results.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            if (!item.TryGetProperty("media_formats", out var formats))
                continue;
            var gif = ReadUrl(formats, "gif");
            var preview = ReadUrl(formats, "tinygif") ?? gif;
            var description = item.TryGetProperty("content_description", out var desc) ? desc.GetString() : null;
            if (TextRules.IsSafeGifUrl(gif) && TextRules.IsSafeGifUrl(preview))
                list.Add(new GifItemDto(id, gif!, preview!, description));
        }
        return list;
    }

    private static string? ReadUrl(JsonElement formats, string name) =>
        formats.TryGetProperty(name, out var node) && node.TryGetProperty("url", out var url) ? url.GetString() : null;
}
