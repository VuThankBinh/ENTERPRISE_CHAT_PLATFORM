namespace InternalConnect.Api.Common;

public class AppException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public static class Errors
{
    public static AppException NotFound(string message = "Không tìm thấy dữ liệu.") =>
        new(404, "NOT_FOUND", message);

    public static AppException Forbidden(string message = "Bạn không có quyền thực hiện thao tác này.") =>
        new(403, "FORBIDDEN", message);

    public static AppException Bad(string code, string message) => new(400, code, message);

    public static AppException Conflict(string message) => new(409, "CONFLICT", message);
}

public static class TextRules
{
    public static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var buffer = new System.Text.StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if (ch is '\n' or '\r' or '\t' || !char.IsControl(ch))
                buffer.Append(ch);
        }

        var text = buffer.ToString().Trim();
        if (text.Length == 0)
            return null;
        return text.Length <= max ? text : text[..max];
    }

    public static string Required(string? value, int max, string message)
    {
        var cleaned = Clean(value, max);
        if (cleaned == null)
            throw Errors.Bad("VALIDATION", message);
        return cleaned;
    }

    public static void EnsurePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8 || password.Length > 128
            || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            throw Errors.Bad("WEAK_PASSWORD", "Mật khẩu cần từ 8 đến 128 ký tự, có ít nhất một chữ và một số.");
        }
    }

    public static string? Color(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var color = value.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$"))
            throw Errors.Bad("INVALID_COLOR", "Màu phải theo dạng #RRGGBB.");
        return color.ToUpperInvariant();
    }

    public static string Preview(Domain.MessageType type, string? content, bool unsent)
    {
        if (unsent)
            return "Tin nhắn đã được thu hồi";
        return type switch
        {
            Domain.MessageType.Image => "Đã gửi một ảnh",
            Domain.MessageType.Video => "Đã gửi một video",
            Domain.MessageType.File => "Đã gửi một tệp",
            Domain.MessageType.Sticker => "Đã gửi một sticker",
            Domain.MessageType.Gif => "Đã gửi một GIF",
            Domain.MessageType.Poll => "Đã tạo một bình chọn",
            Domain.MessageType.System => Trim(content, 120) ?? "Thông báo",
            _ => Trim(RenderTokens(content), 120) ?? "Tin nhắn"
        };
    }

    public static string RenderTokens(string? content)
    {
        if (string.IsNullOrEmpty(content))
            return "";
        return System.Text.RegularExpressions.Regex.Replace(content, @"@\[all\]", "@Tất cả");
    }

    public static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var text = value.Trim();
        return text.Length <= max ? text : text[..max];
    }

    public static bool IsSafeGifUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            return false;
        var host = uri.Host.ToLowerInvariant();
        return host is "media.tenor.com" or "media.giphy.com" or "i.giphy.com"
            || host.EndsWith(".tenor.com", StringComparison.Ordinal)
            || host.EndsWith(".giphy.com", StringComparison.Ordinal);
    }
}

public static class IconCatalog
{
    public static readonly string[] Names =
    [
        "AlarmClock", "AtSign", "BarChart3", "Bell", "BellOff", "Bookmark", "Check", "CheckCheck",
        "Circle", "Contact", "Copy", "Crown", "Download", "Eye", "FileText", "Folder", "Forward",
        "HardDrive", "Hash", "Heart", "Home", "Image", "ImagePlus", "Info", "LayoutDashboard",
        "Lock", "LogOut", "MessageCircle", "MessagesSquare", "Moon", "MoreVertical", "Paintbrush",
        "Palette", "Paperclip", "Pencil", "Phone", "Pin", "PinOff", "Play", "Plus", "RefreshCw",
        "Reply", "ScrollText", "Search", "Send", "Settings", "Shield", "SlidersHorizontal", "Smile",
        "Star", "Sticker", "Sun", "Trash2", "Unlock", "UserMinus", "UserPlus", "Users", "Volume2",
        "VolumeX", "ArrowLeft", "X", "Sparkles", "Gauge", "Files", "Wrench", "Megaphone"
    ];

    public static bool IsAllowed(string? name) => name != null && Names.Contains(name);
}

public static class ReactionSet
{
    public static readonly string[] Allowed = ["❤️", "😂", "😮", "😢", "😡", "👍"];

    public static bool IsAllowed(string? emoji) => emoji != null && Allowed.Contains(emoji);
}
