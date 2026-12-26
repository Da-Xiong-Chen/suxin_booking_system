using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CounselingBooking.Models;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CounselingBooking.Services;

public record AdminAccount(string Username, string PasswordHash);

public sealed class AdminCredentials
{
    private readonly PasswordHasher<AdminAccount> hasher = new();
    private readonly AdminAccount account;

    public AdminCredentials(string dataDirectory)
    {
        var accountPath = Path.Combine(dataDirectory, "admin-account.json");
        if (File.Exists(accountPath))
        {
            account = JsonSerializer.Deserialize<AdminAccount>(File.ReadAllText(accountPath))
                ?? throw new InvalidOperationException("管理員帳號檔案無法讀取。");
            return;
        }
        var configuredPassword = Environment.GetEnvironmentVariable("COUNSELING_ADMIN_PASSWORD");
        // Windows 啟動器清除環境變數時可能留下空字串；未設定時仍應產生隨機密碼。
        var password = string.IsNullOrWhiteSpace(configuredPassword)
            ? "Suxin-" + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(18))
            : configuredPassword;
        if (password.Length < 12) throw new InvalidOperationException("首次管理員密碼至少需要 12 字元。");
        var initial = new AdminAccount("admin", "");
        account = initial with { PasswordHash = hasher.HashPassword(initial, password) };
        File.WriteAllText(accountPath, JsonSerializer.Serialize(account, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dataDirectory, "admin-access.txt"),
            "舒心諮商預約系統｜本機管理員\n帳號：admin\n密碼：" + password
            + "\n\n請保管此檔案，不要放入 Git 或公開分享。\n密碼只在首次建立時產生；重新啟動不會重設。\n", Encoding.UTF8);
    }

    public bool Verify(string? username, string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 200) return false;
        // 未知帳號也執行同一個雜湊驗證，避免以回應時間區分帳號。
        var result = hasher.VerifyHashedPassword(account, account.PasswordHash, password);
        return username?.Trim() == account.Username && result != PasswordVerificationResult.Failed;
    }
}

public sealed class AdminCsrfFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!HttpMethods.IsGet(context.HttpContext.Request.Method)
            && !HttpMethods.IsHead(context.HttpContext.Request.Method))
        {
            try { await antiforgery.ValidateRequestAsync(context.HttpContext); }
            catch (AntiforgeryValidationException)
            {
                return Results.Problem(statusCode: 400, title: "驗證碼已失效，請重新整理頁面後再試。" );
            }
        }
        return await next(context);
    }
}

public static class GuestAccess
{
    public static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public static bool IsAllowed(HttpRequest request, Booking booking)
    {
        if (!AuthenticationHeaderValue.TryParse(request.Headers.Authorization, out var header)
            || !header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(header.Parameter) || header.Parameter.Length > 200) return false;
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(header.Parameter));
        var expected = Convert.FromHexString(booking.ManagementTokenHash);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

public static class DatabaseErrors
{
    // 兩個操作互相衝突：重複、鎖定逾時、序列化失敗或死結。
    public static bool IsConflict(Exception error) => Unwrap(error) is PostgresException {
        SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.LockNotAvailable
            or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected };

    // 資料庫連不上或正在啟動，稍後重試就有機會成功。
    public static bool IsUnavailable(Exception error) => Unwrap(error) is NpgsqlException { IsTransient: true };

    private static Exception Unwrap(Exception error) => error is PostgresException or NpgsqlException
        ? error : error.InnerException is { } inner ? Unwrap(inner) : error;
}
