using System.Net;
using System.Threading.RateLimiting;
using CounselingBooking.Endpoints;
using CounselingBooking.Persistence;
using CounselingBooking.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var contentRoot = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"))
    ? AppContext.BaseDirectory : Directory.GetCurrentDirectory();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = contentRoot });
builder.WebHost.UseUrls(builder.Configuration["urls"] ?? "http://127.0.0.1:5198");
var dataDirectory = Path.GetFullPath(Environment.GetEnvironmentVariable("COUNSELING_DATA_DIR")
    ?? Path.Combine(contentRoot, "data"));
Directory.CreateDirectory(dataDirectory);

// 只在明確使用本機隧道時信任其轉送標頭。
// 代理必須連到 127.0.0.1 或 ::1；其他來源不能以標頭冒充 HTTPS 或訪客 IP。
var trustCloudflareTunnel = string.Equals(
    Environment.GetEnvironmentVariable("COUNSELING_TRUST_CLOUDFLARE"), "true", StringComparison.OrdinalIgnoreCase);
var trustLocalhostRunTunnel = string.Equals(
    Environment.GetEnvironmentVariable("COUNSELING_TRUST_LOCALHOST_RUN"), "true", StringComparison.OrdinalIgnoreCase);
var trustForwardedTunnel = trustCloudflareTunnel || trustLocalhostRunTunnel;
// 部分 SSH 隧道不提供外部 HTTPS 資訊；僅由部署者明確指定 HTTPS 終止模式。
var tunnelUsesHttps = trustForwardedTunnel && string.Equals(
    Environment.GetEnvironmentVariable("COUNSELING_TUNNEL_HTTPS"), "true", StringComparison.OrdinalIgnoreCase);
if (trustForwardedTunnel)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options => {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardedForHeaderName = trustCloudflareTunnel ? "CF-Connecting-IP" : "X-Forwarded-For";
        options.ForwardedProtoHeaderName = "X-Forwarded-Proto";
        options.ForwardLimit = 1;
        // 移除預設的 127.0.0.0/8 網段，改成只接受這兩個確切的本機代理位址。
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);
    });
}

builder.Services.AddProblemDetails();
var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("請設定 ConnectionStrings__Default（PostgreSQL 連線字串）。");
builder.Services.AddDbContext<BookingDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(new AdminCredentials(dataDirectory));
builder.Services.AddDataProtection().SetApplicationName("SuxinCounselingBooking")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "keys")));
builder.Services.AddAntiforgery(options => {
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "suxin.booking.csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = tunnelUsesHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options => {
    options.Cookie.Name = "suxin.booking.admin";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = tunnelUsesHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(2);
    options.Events.OnRedirectToLogin = context => Results.Problem(statusCode: 401, title: "請先登入管理後台。").ExecuteAsync(context.HttpContext);
    options.Events.OnRedirectToAccessDenied = context => Results.Problem(statusCode: 403, title: "沒有執行此操作的權限。").ExecuteAsync(context.HttpContext);
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options => {
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
    options.AddPolicy("booking", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
    options.OnRejected = async (context, cancellationToken) => {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await Results.Problem(statusCode: 429, title: "操作次數較多，請稍後再試。").ExecuteAsync(context.HttpContext);
    };
});

var app = builder.Build();
if (tunnelUsesHttps)
{
    app.Use(async (context, next) => {
        var peer = context.Connection.RemoteIpAddress;
        if (peer?.IsIPv4MappedToIPv6 == true) peer = peer.MapToIPv4();
        // 在還原訪客 IP 之前核對直接連線者，只接受本機加密隧道的 HTTPS 終止設定。
        if (IPAddress.Loopback.Equals(peer) || IPAddress.IPv6Loopback.Equals(peer))
            context.Request.Headers["X-Forwarded-Proto"] = "https";
        await next(context);
    });
}
// 必須先還原 HTTPS 與訪客 IP，後續 Cookie、CSRF 與頻率限制才會使用正確資訊。
if (trustForwardedTunnel) app.UseForwardedHeaders();
app.UseExceptionHandler();
app.Use(async (context, next) => {
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    if (context.Request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
// 只提供 wwwroot 裡的靜態檔案；data 與帳號檔案不在公開路徑。
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// 資料庫可能比網站晚啟動；連不上時等待重試，最多約一分鐘。
for (var attempt = 1; ; attempt++)
{
    try
    {
        using var scope = app.Services.CreateScope();
        await DemoData.InitializeAsync(scope.ServiceProvider.GetRequiredService<BookingDbContext>());
        break;
    }
    catch (Exception error) when (attempt < 30 && DatabaseErrors.IsUnavailable(error))
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
    }
}
app.MapPublicEndpoints();
app.MapAdminEndpoints();
app.Run();
