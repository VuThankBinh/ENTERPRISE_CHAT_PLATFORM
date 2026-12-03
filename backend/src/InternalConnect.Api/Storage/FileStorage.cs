using Amazon.S3;
using Amazon.S3.Model;
using InternalConnect.Api.Common;

namespace InternalConnect.Api.Storage;

public interface IFileStorage
{
    Task EnsureReadyAsync(CancellationToken ct);
    Task PutAsync(string key, Stream data, string contentType, CancellationToken ct);
    Task<FileRead> OpenAsync(string key, long? start, long? end, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

public record FileRead(Stream Stream, long Start, long End, long Total, bool IsPartial);

public class S3FileStorage : IFileStorage, IDisposable
{
    private readonly IAmazonS3 _client;
    private readonly string _bucket;

    public S3FileStorage(IConfiguration configuration)
    {
        var endpoint = configuration["MINIO_ENDPOINT"] ?? "http://localhost:9000";
        var access = configuration["MINIO_ACCESS_KEY"] ?? "";
        var secret = configuration["MINIO_SECRET_KEY"] ?? "";
        _bucket = configuration["MINIO_BUCKET"] ?? "uploads";
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(secret))
            throw new InvalidOperationException("MINIO_ACCESS_KEY và MINIO_SECRET_KEY là bắt buộc khi dùng MinIO.");

        _client = new AmazonS3Client(access, secret, new AmazonS3Config
        {
            ServiceURL = endpoint,
            ForcePathStyle = true,
            AuthenticationRegion = "us-east-1"
        });
    }

    public async Task EnsureReadyAsync(CancellationToken ct)
    {
        try
        {
            await _client.PutBucketAsync(new PutBucketRequest { BucketName = _bucket }, ct);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
        {
        }
    }

    public async Task PutAsync(string key, Stream data, string contentType, CancellationToken ct)
    {
        await _client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            InputStream = data,
            ContentType = contentType,
            AutoCloseStream = false
        }, ct);
    }

    public async Task<FileRead> OpenAsync(string key, long? start, long? end, CancellationToken ct)
    {
        var meta = await _client.GetObjectMetadataAsync(_bucket, key, ct);
        var total = meta.ContentLength;
        if (total <= 0)
        {
            var full = await _client.GetObjectAsync(_bucket, key, ct);
            return new FileRead(full.ResponseStream, 0, Math.Max(0, total - 1), total, false);
        }

        var from = start ?? 0;
        var to = end ?? (total - 1);
        if (from < 0 || to < from || from >= total)
            throw Errors.Bad("RANGE", "Vùng byte không hợp lệ.");
        to = Math.Min(to, total - 1);
        var request = new GetObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            ByteRange = new ByteRange(from, to)
        };
        var response = await _client.GetObjectAsync(request, ct);
        var partial = start.HasValue || end.HasValue;
        return new FileRead(response.ResponseStream, from, to, total, partial);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        await _client.DeleteObjectAsync(_bucket, key, ct);
    }

    public void Dispose() => _client.Dispose();
}

public class LocalFileStorage(IConfiguration configuration) : IFileStorage
{
    private readonly string _root = configuration["LOCAL_STORAGE_PATH"] ?? "/data/uploads";

    public Task EnsureReadyAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_root);
        return Task.CompletedTask;
    }

    public async Task PutAsync(string key, Stream data, string contentType, CancellationToken ct)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var output = File.Create(path);
        await data.CopyToAsync(output, ct);
    }

    public Task<FileRead> OpenAsync(string key, long? start, long? end, CancellationToken ct)
    {
        var path = Resolve(key);
        if (!File.Exists(path))
            throw Errors.NotFound("Tệp không còn tồn tại.");
        var info = new FileInfo(path);
        var total = info.Length;
        var from = start ?? 0;
        var to = Math.Min(end ?? (total - 1), total - 1);
        if (from < 0 || to < from)
            throw Errors.Bad("RANGE", "Vùng byte không hợp lệ.");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (from > 0)
            stream.Seek(from, SeekOrigin.Begin);
        var length = to - from + 1;
        return Task.FromResult(new FileRead(new LimitedStream(stream, length), from, to, total, start.HasValue || end.HasValue));
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        var path = Resolve(key);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    private string Resolve(string key)
    {
        var combined = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(_root);
        if (!combined.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw Errors.Bad("PATH", "Đường dẫn tệp không hợp lệ.");
        return combined;
    }

    private sealed class LimitedStream(Stream inner, long length) : Stream
    {
        private readonly long _length = length;
        private long _remaining = length;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0)
                return 0;
            var read = inner.Read(buffer, offset, (int)Math.Min(count, _remaining));
            _remaining -= read;
            return read;
        }
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            if (_remaining <= 0)
                return 0;
            var read = await inner.ReadAsync(buffer.AsMemory(offset, (int)Math.Min(count, _remaining)), cancellationToken);
            _remaining -= read;
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}

public static class FileRules
{
    private static readonly Dictionary<string, string[]> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = ["image/jpeg"],
        [".jpeg"] = ["image/jpeg"],
        [".png"] = ["image/png"],
        [".gif"] = ["image/gif"],
        [".webp"] = ["image/webp"],
        [".mp4"] = ["video/mp4"],
        [".webm"] = ["video/webm"],
        [".mov"] = ["video/quicktime"],
        [".pdf"] = ["application/pdf"],
        [".docx"] = ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"],
        [".xlsx"] = ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"],
        [".pptx"] = ["application/vnd.openxmlformats-officedocument.presentationml.presentation"],
        [".zip"] = ["application/zip", "application/x-zip-compressed"]
    };

    public static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

    public static (string Extension, string ContentType) Validate(string originalName, string? contentType, ReadOnlySpan<byte> header, string purpose)
    {
        var extension = Path.GetExtension(Path.GetFileName(originalName)).ToLowerInvariant();
        if (!Types.TryGetValue(extension, out var allowed))
            throw Errors.Bad("FILE_TYPE", "Định dạng tệp không được phép.");

        var normalized = string.IsNullOrWhiteSpace(contentType) ? allowed[0] : contentType.Split(';')[0].Trim().ToLowerInvariant();
        if (normalized != "application/octet-stream" && !allowed.Contains(normalized))
            throw Errors.Bad("FILE_TYPE", "MIME type không khớp phần mở rộng.");

        if (!MagicMatches(extension, header))
            throw Errors.Bad("FILE_TYPE", "Nội dung tệp không khớp định dạng khai báo.");

        if (purpose is "avatar" or "sticker" or "background" or "branding" && !ImageExtensions.Contains(extension))
            throw Errors.Bad("FILE_TYPE", "Chỉ chấp nhận ảnh cho mục đích này.");

        return (extension, allowed[0]);
    }

    public static string SafeDisplayName(string originalName)
    {
        var name = Path.GetFileName(originalName).Replace("\r", "").Replace("\n", "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            return "tep";
        var cleaned = new string(name.Where(ch => ch >= ' ' && ch != '"' && ch != '\\' && ch != '/').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "tep" : (cleaned.Length > 180 ? cleaned[..180] : cleaned);
    }

    private static bool MagicMatches(string extension, ReadOnlySpan<byte> header)
    {
        if (header.Length < 4)
            return false;
        return extension switch
        {
            ".jpg" or ".jpeg" => header[0] == 0xFF && header[1] == 0xD8,
            ".png" => header.Length >= 8 && header[0] == 137 && header[1] == 80 && header[2] == 78 && header[3] == 71,
            ".gif" => header.Length >= 6 && header[0] == (byte)'G' && header[1] == (byte)'I' && header[2] == (byte)'F',
            ".webp" => header.Length >= 12 && header[0] == (byte)'R' && header[8] == (byte)'W' && header[9] == (byte)'E',
            ".pdf" => header[0] == (byte)'%' && header[1] == (byte)'P' && header[2] == (byte)'D' && header[3] == (byte)'F',
            ".zip" or ".docx" or ".xlsx" or ".pptx" => header[0] == (byte)'P' && header[1] == (byte)'K',
            ".mp4" or ".mov" => header.Length >= 12 && header[4] == (byte)'f' && header[5] == (byte)'t' && header[6] == (byte)'y' && header[7] == (byte)'p',
            ".webm" => header[0] == 0x1A && header[1] == 0x45 && header[2] == 0xDF && header[3] == 0xA3,
            _ => false
        };
    }
}
