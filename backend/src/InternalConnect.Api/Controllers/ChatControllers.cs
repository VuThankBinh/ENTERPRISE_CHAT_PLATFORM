using InternalConnect.Api.Common;
using InternalConnect.Api.Contracts;
using InternalConnect.Api.Domain;
using InternalConnect.Api.Security;
using InternalConnect.Api.Services;
using InternalConnect.Api.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace InternalConnect.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/conversations")]
public class ConversationsController(ConversationAppService conversations, MessageAppService messages) : ControllerBase
{
    [HttpGet]
    public Task<List<ConversationDto>> List(CancellationToken ct) => conversations.ListAsync(User.GetUserId(), ct);

    [HttpGet("{id:guid}")]
    public Task<ConversationDetailDto> Get(Guid id, CancellationToken ct) => conversations.GetAsync(User.GetUserId(), id, ct);

    [HttpPost("direct")]
    public Task<ConversationDetailDto> Direct(CreateDirectRequest request, CancellationToken ct) => conversations.CreateDirectAsync(User.GetUserId(), request.UserId, ct);

    [HttpPost("groups")]
    public Task<ConversationDetailDto> Group(CreateGroupRequest request, CancellationToken ct) =>
        conversations.CreateGroupAsync(User.GetUserId(), request.Name, request.MemberIds ?? [], HttpContext.Connection.RemoteIpAddress?.ToString(), ct);

    [HttpPut("{id:guid}")]
    public Task<ConversationDetailDto> Rename(Guid id, RenameConversationRequest request, CancellationToken ct) => conversations.RenameAsync(User.GetUserId(), id, request.Name, ct);

    [HttpPut("{id:guid}/avatar")]
    public Task<ConversationDetailDto> Avatar(Guid id, FileIdRequest request, CancellationToken ct) => conversations.SetAvatarAsync(User.GetUserId(), id, request.FileId, ct);

    [HttpPost("{id:guid}/members")]
    public Task<ConversationDetailDto> AddMembers(Guid id, AddMembersRequest request, CancellationToken ct) =>
        conversations.AddMembersAsync(User.GetUserId(), id, request.UserIds ?? [], ct);

    [HttpDelete("{id:guid}/members/{userId:guid}")]
    public Task<ConversationDetailDto> Remove(Guid id, Guid userId, CancellationToken ct) => conversations.RemoveMemberAsync(User.GetUserId(), id, userId, ct);

    [HttpPost("{id:guid}/leave")]
    public async Task<IActionResult> Leave(Guid id, CancellationToken ct)
    {
        await conversations.LeaveAsync(User.GetUserId(), id, ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/members/{userId:guid}/role")]
    public Task<ConversationDetailDto> Role(Guid id, Guid userId, SetRoleRequest request, CancellationToken ct) =>
        conversations.SetRoleAsync(User.GetUserId(), id, userId, request.Role, ct);

    [HttpPut("{id:guid}/members/{userId:guid}/nickname")]
    public Task<ConversationDetailDto> Nickname(Guid id, Guid userId, SetNicknameRequest request, CancellationToken ct) =>
        conversations.SetGroupNicknameAsync(User.GetUserId(), id, userId, request.Nickname, ct);

    [HttpPut("{id:guid}/settings")]
    public Task<ConversationDetailDto> Settings(Guid id, UpdateConversationSettingsRequest request, CancellationToken ct) =>
        conversations.UpdateSettingsAsync(User.GetUserId(), id, request, ct);

    [HttpPost("{id:guid}/settings/reset")]
    public Task<ConversationDetailDto> Reset(Guid id, CancellationToken ct) => conversations.ResetAppearanceAsync(User.GetUserId(), id, ct);

    [HttpGet("{id:guid}/members")]
    public Task<List<MemberDto>> Members(Guid id, CancellationToken ct) => conversations.MembersAsync(User.GetUserId(), id, ct);

    [HttpGet("{id:guid}/messages")]
    public Task<MessagesPageDto> Messages(Guid id, [FromQuery] Guid? before, [FromQuery] int limit = 40, CancellationToken ct = default) =>
        messages.ListAsync(User.GetUserId(), id, before, limit, ct);

    [HttpPost("{id:guid}/messages")]
    public Task<MessageDto> Send(Guid id, SendMessageRequest request, CancellationToken ct) => messages.SendAsync(User.GetUserId(), id, request, ct);

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, MarkReadRequest request, CancellationToken ct)
    {
        await messages.MarkReadAsync(User.GetUserId(), id, request.MessageId, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/pins")]
    public Task<List<MessageDto>> Pins(Guid id, CancellationToken ct) => messages.PinsAsync(User.GetUserId(), id, ct);

    [HttpGet("{id:guid}/search")]
    public Task<List<MessageDto>> Search(Guid id, [FromQuery] string q, [FromQuery] int limit = 30, CancellationToken ct = default) =>
        messages.SearchAsync(User.GetUserId(), id, q, limit, ct);

    [HttpGet("{id:guid}/media")]
    public Task<List<AttachmentDto>> Media(Guid id, [FromQuery] string? kind, CancellationToken ct) => messages.MediaAsync(User.GetUserId(), id, kind, ct);
}

[ApiController]
[Authorize]
[Route("api")]
public class MessagesController(MessageAppService messages) : ControllerBase
{
    [HttpPut("messages/{id:guid}")]
    public Task<MessageDto> Edit(Guid id, EditMessageRequest request, CancellationToken ct) => messages.EditAsync(User.GetUserId(), id, request, ct);

    [HttpPost("messages/{id:guid}/unsend")]
    public async Task<IActionResult> Unsend(Guid id, CancellationToken ct)
    {
        await messages.UnsendAsync(User.GetUserId(), id, ct);
        return NoContent();
    }

    [HttpDelete("messages/{id:guid}")]
    public async Task<IActionResult> Hide(Guid id, CancellationToken ct)
    {
        await messages.HideAsync(User.GetUserId(), id, ct);
        return NoContent();
    }

    [HttpPost("messages/{id:guid}/forward")]
    public async Task<IActionResult> Forward(Guid id, ForwardRequest request, CancellationToken ct)
    {
        await messages.ForwardAsync(User.GetUserId(), id, request.ConversationIds ?? [], ct);
        return NoContent();
    }

    [HttpPost("messages/{id:guid}/pin")]
    public async Task<IActionResult> Pin(Guid id, CancellationToken ct)
    {
        await messages.PinAsync(User.GetUserId(), id, true, ct);
        return NoContent();
    }

    [HttpDelete("messages/{id:guid}/pin")]
    public async Task<IActionResult> Unpin(Guid id, CancellationToken ct)
    {
        await messages.PinAsync(User.GetUserId(), id, false, ct);
        return NoContent();
    }

    [HttpPost("messages/{id:guid}/favorite")]
    public async Task<IActionResult> Favorite(Guid id, CancellationToken ct)
    {
        await messages.FavoriteAsync(User.GetUserId(), id, true, ct);
        return NoContent();
    }

    [HttpDelete("messages/{id:guid}/favorite")]
    public async Task<IActionResult> Unfavorite(Guid id, CancellationToken ct)
    {
        await messages.FavoriteAsync(User.GetUserId(), id, false, ct);
        return NoContent();
    }

    [HttpPost("messages/{id:guid}/reactions")]
    public async Task<IActionResult> React(Guid id, ReactionRequest request, CancellationToken ct)
    {
        await messages.ReactAsync(User.GetUserId(), id, request.Emoji, true, ct);
        return NoContent();
    }

    [HttpDelete("messages/{id:guid}/reactions")]
    public async Task<IActionResult> Unreact(Guid id, ReactionRequest request, CancellationToken ct)
    {
        await messages.ReactAsync(User.GetUserId(), id, request.Emoji, false, ct);
        return NoContent();
    }

    [HttpGet("messages/{id:guid}/reads")]
    public Task<List<ReaderDto>> Reads(Guid id, CancellationToken ct) => messages.ReadersAsync(User.GetUserId(), id, ct);

    [HttpGet("messages/favorites")]
    public Task<MessagesPageDto> Favorites([FromQuery] Guid? before, [FromQuery] int limit = 30, CancellationToken ct = default) =>
        messages.FavoritesAsync(User.GetUserId(), before, limit, ct);

    [HttpPost("polls/{id:guid}/vote")]
    public async Task<IActionResult> Vote(Guid id, VoteRequest request, CancellationToken ct)
    {
        await messages.VoteAsync(User.GetUserId(), id, request.OptionIds ?? [], ct);
        return NoContent();
    }
}

[ApiController]
[Authorize]
[Route("api")]
public class MediaController(FileAppService files, StickerService stickers, GifService gifs, VapidStore vapid, NotificationDispatcher notifications) : ControllerBase
{
    [HttpPost("files")]
    [EnableRateLimiting("upload")]
    [RequestSizeLimit(220_000_000)]
    public async Task<StoredFileDto> Upload(IFormFile file, [FromQuery] string purpose, CancellationToken ct)
    {
        if (string.Equals(purpose, "branding", StringComparison.OrdinalIgnoreCase) && !User.IsInRole("Admin"))
            throw Errors.Forbidden("Chỉ quản trị viên mới tải tài sản hệ thống.");
        return await files.UploadAsync(User.GetUserId(), file, purpose, ct);
    }

    [AllowAnonymous]
    [HttpGet("files/{id:guid}/content")]
    public async Task<IActionResult> Content(Guid id, [FromQuery] string uid, [FromQuery] long exp, [FromQuery] string sig, CancellationToken ct)
    {
        if (!Guid.TryParse(uid, out var userId))
            return Unauthorized();
        var signer = HttpContext.RequestServices.GetRequiredService<UrlSigner>();
        if (!signer.TryValidate(id, userId, exp, sig))
            return Unauthorized();
        return await WriteFileAsync(await files.OpenAsync(id, userId, RangeStart(), RangeEnd(), ct), ct);
    }

    [AllowAnonymous]
    [HttpGet("public/files/{id:guid}")]
    public async Task<IActionResult> PublicFile(Guid id, CancellationToken ct)
    {
        var file = await files.PublicBrandingAsync(id, ct);
        if (file == null)
            return NotFound();
        var storage = HttpContext.RequestServices.GetRequiredService<IFileStorage>();
        var read = await storage.OpenAsync(file.StorageKey, RangeStart(), RangeEnd(), ct);
        return await WriteFileAsync((file, read), ct);
    }

    [HttpGet("stickers/packs")]
    public Task<List<StickerPackDto>> Packs(CancellationToken ct) => stickers.PacksAsync(User.GetUserId(), ct);

    [HttpPost("stickers/packs")]
    public Task<StickerPackDto> CreatePack(CreatePackRequest request, CancellationToken ct) => stickers.CreatePackAsync(User.GetUserId(), request.Name, ct);

    [HttpPost("stickers/packs/{id:guid}")]
    public Task<StickerBriefDto> AddSticker(Guid id, FileIdRequest request, CancellationToken ct) =>
        stickers.AddAsync(User.GetUserId(), id, request.FileId, User.IsInRole("Admin"), ct);

    [HttpPost("stickers/{id:guid}/favorite")]
    public async Task<IActionResult> Favorite(Guid id, CancellationToken ct)
    {
        await stickers.FavoriteAsync(User.GetUserId(), id, true, ct);
        return NoContent();
    }

    [HttpDelete("stickers/{id:guid}/favorite")]
    public async Task<IActionResult> Unfavorite(Guid id, CancellationToken ct)
    {
        await stickers.FavoriteAsync(User.GetUserId(), id, false, ct);
        return NoContent();
    }

    [HttpGet("stickers/favorites")]
    public Task<List<StickerBriefDto>> FavoriteStickers(CancellationToken ct) => stickers.FavoritesAsync(User.GetUserId(), ct);

    [HttpGet("gifs")]
    public Task<List<GifItemDto>> Gifs([FromQuery] string? q, CancellationToken ct) => gifs.SearchAsync(q, ct);

    [HttpGet("notifications")]
    public Task<List<NotificationDto>> Notifications([FromQuery] int limit = 30, CancellationToken ct = default) => notifications.ListAsync(User.GetUserId(), limit, ct);

    [HttpPost("notifications/read")]
    public async Task<IActionResult> ReadNotifications([FromQuery] Guid? conversationId, CancellationToken ct)
    {
        await notifications.MarkReadAsync(User.GetUserId(), conversationId, ct);
        return NoContent();
    }

    [HttpGet("push/public-key")]
    public async Task<object> PublicKey(CancellationToken ct)
    {
        var keys = await vapid.GetAsync(ct);
        return new { publicKey = keys.PublicKey };
    }

    [HttpPost("push/subscribe")]
    public async Task<IActionResult> Subscribe(PushSubscribeRequest request, CancellationToken ct)
    {
        await notifications.SubscribeAsync(User.GetUserId(), request.Endpoint, request.P256dh, request.Auth, ct);
        return NoContent();
    }

    [HttpDelete("push/subscribe")]
    public async Task<IActionResult> Unsubscribe(PushUnsubscribeRequest request, CancellationToken ct)
    {
        await notifications.UnsubscribeAsync(User.GetUserId(), request.Endpoint, ct);
        return NoContent();
    }

    private long? RangeStart()
    {
        var header = Request.Headers.Range.ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
            return null;
        var part = header[6..].Split('-')[0];
        return long.TryParse(part, out var value) ? value : null;
    }

    private long? RangeEnd()
    {
        var header = Request.Headers.Range.ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
            return null;
        var parts = header[6..].Split('-');
        return parts.Length > 1 && long.TryParse(parts[1], out var value) ? value : null;
    }

    private async Task<IActionResult> WriteFileAsync((StoredFile File, FileRead Read) payload, CancellationToken ct)
    {
        var file = payload.File;
        var read = payload.Read;
        Response.ContentType = file.ContentType;
        Response.Headers.AcceptRanges = "bytes";
        Response.Headers.XContentTypeOptions = "nosniff";
        if (file.ContentType == "image/svg+xml")
            Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        var inline = file.ContentType.StartsWith("image/") || file.ContentType.StartsWith("video/");
        var name = Uri.EscapeDataString(file.OriginalName);
        Response.Headers.ContentDisposition = $"{(inline ? "inline" : "attachment")}; filename*=UTF-8''{name}";
        if (read.IsPartial)
        {
            Response.StatusCode = StatusCodes.Status206PartialContent;
            Response.Headers.ContentRange = $"bytes {read.Start}-{read.End}/{read.Total}";
            Response.ContentLength = read.End - read.Start + 1;
        }
        else
            Response.ContentLength = read.Total;
        await read.Stream.CopyToAsync(Response.Body, ct);
        await read.Stream.DisposeAsync();
        return new EmptyResult();
    }
}
