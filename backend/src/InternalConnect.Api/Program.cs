using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using InternalConnect.Api.Common;
using InternalConnect.Api.Data;
using InternalConnect.Api.Hubs;
using InternalConnect.Api.Security;
using InternalConnect.Api.Services;
using InternalConnect.Api.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

var postgres = configuration.GetConnectionString("Postgres");
if (string.IsNullOrWhiteSpace(postgres))
    throw new InvalidOperationException("Thiếu ConnectionStrings:Postgres.");
var redisConnection = configuration.GetConnectionString("Redis") ?? "localhost:6379";
if (!redisConnection.Contains("abortConnect", StringComparison.OrdinalIgnoreCase))
    redisConnection += ",abortConnect=false";
var uploadMb = int.TryParse(configuration["MAX_UPLOAD_MB"], out var configuredMb) ? configuredMb : 25;
var bodyLimit = (uploadMb + 8L) * 1024 * 1024;

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = bodyLimit);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options => options.MultipartBodyLengthLimit = bodyLimit);

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(postgres).UseSnakeCaseNamingConvention());
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
if (string.Equals(configuration["STORAGE_PROVIDER"], "local", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
else
    builder.Services.AddSingleton<IFileStorage, S3FileStorage>();

builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<UrlSigner>();
builder.Services.AddSingleton<PresenceService>();
builder.Services.AddSingleton<RealtimeEvents>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<FileAppService>();
builder.Services.AddScoped<VapidStore>();
builder.Services.AddScoped<NotificationDispatcher>();
builder.Services.AddScoped<MessageAppService>();
builder.Services.AddScoped<ConversationAppService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<StickerService>();
builder.Services.AddScoped<GifService>();
builder.Services.AddScoped<DbSeeder>();
builder.Services.AddHttpClient("tenor", client => client.Timeout = TimeSpan.FromSeconds(12));

var secret = configuration["JWT_SECRET"];
if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
    throw new InvalidOperationException("JWT_SECRET phải được cấu hình và dài ít nhất 32 ký tự.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ValidIssuer = configuration["JWT_ISSUER"] ?? "InternalConnect",
        ValidAudience = configuration["JWT_AUDIENCE"] ?? "InternalConnect",
        IssuerSigningKey = new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(secret)),
        ClockSkew = TimeSpan.FromSeconds(30),
        RoleClaimType = "role",
        NameClaimType = "name"
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(accessToken) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                context.Token = accessToken;
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();

var origins = (configuration["CORS_ORIGINS"] ?? "http://localhost:5173,http://localhost:8080")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(options => options.AddPolicy("app", policy =>
    policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "ip",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("upload", http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst("sub")?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "ip",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 40, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "ip",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 400, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 64 * 1024)
    .AddJsonProtocol(options => options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
builder.Services.AddHealthChecks().AddNpgSql(postgres, name: "postgres").AddRedis(redisConnection, name: "redis");

var app = builder.Build();
await InitializeAsync(app);

app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (error is AppException appError)
    {
        context.Response.StatusCode = appError.Status;
        await context.Response.WriteAsJsonAsync(new { code = appError.Code, message = appError.Message });
        return;
    }
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Errors");
    logger.LogError(error, "Lỗi chưa xử lý");
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new { code = "ERROR", message = "Đã có lỗi xảy ra." });
}));
app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
app.UseRouting();
app.UseCors("app");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true && context.User.HasClaim("mcp", "1"))
    {
        var path = context.Request.Path.Value ?? "";
        var allowed = path.StartsWith("/api/auth/change-password", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/auth/logout", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/me", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/public", StringComparison.OrdinalIgnoreCase);
        if (!allowed)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { code = "MUST_CHANGE_PASSWORD", message = "Bạn cần đổi mật khẩu trước khi tiếp tục." });
            return;
        }
    }
    await next();
});
app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat");
app.MapHealthChecks("/health");
app.Run();

static async Task InitializeAsync(WebApplication app)
{
    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    if (!app.Configuration.GetValue("AUTO_MIGRATE", true))
        return;
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
    Exception? last = null;
    for (var attempt = 1; attempt <= 20; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            await storage.EnsureReadyAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync(CancellationToken.None);
            logger.LogInformation("Cơ sở dữ liệu và kho tệp đã sẵn sàng.");
            return;
        }
        catch (Exception ex) when (attempt < 20)
        {
            last = ex;
            logger.LogWarning(ex, "Hệ thống phụ thuộc chưa sẵn sàng, thử lại {Attempt}/20.", attempt);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            last = ex;
        }
    }
    logger.LogError(last, "Không khởi tạo được cơ sở dữ liệu hoặc kho tệp.");
    throw last ?? new InvalidOperationException("Không khởi tạo được hệ thống.");
}
