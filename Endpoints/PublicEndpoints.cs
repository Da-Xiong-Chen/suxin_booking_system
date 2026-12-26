using System.Globalization;
using System.Text;
using CounselingBooking.Contracts;
using CounselingBooking.Models;
using CounselingBooking.Persistence;
using CounselingBooking.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace CounselingBooking.Endpoints;

public static class PublicEndpoints
{
    public static void MapPublicEndpoints(this IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api");
        api.MapGet("/health", () => Results.Ok(new { status = "ok", storage = "PostgreSQL" }));
        api.MapGet("/config", async (BookingDbContext database) => Results.Ok(new {
            clinicName = "舒心心理諮商所", isDemo = true, timeZone = "Asia/Taipei",
            today = ClinicTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            services = ClinicServices.All,
            counselors = (await database.Counselors.AsNoTracking()
                .Where(c => OfficialCounselorCatalog.Names.Contains(c.Name)).ToListAsync())
                .OrderBy(c => OfficialCounselorCatalog.OrderOf(c.Name)).ToArray()
        }));
        api.MapGet("/session", (HttpContext context, IAntiforgery antiforgery) => {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Results.Ok(new { authenticated = context.User.Identity?.IsAuthenticated == true,
                username = context.User.Identity?.Name, csrfToken = tokens.RequestToken });
        });
        api.MapGet("/slots", GetSlots);
        api.MapPost("/bookings", CreateBooking).RequireRateLimiting("booking");
        api.MapGet("/bookings/{reference}", GetBooking);
        api.MapPost("/bookings/{reference}/cancel", CancelBooking).RequireRateLimiting("booking");
        api.MapGet("/bookings/{reference}/calendar", GetCalendar);
    }

    private static async Task<IResult> GetSlots(BookingDbContext database, string? from, string? to, int? counselorId)
    {
        if (!ClinicTime.TryRange(from, to, out var start, out var end))
            return InputValidation.Field("date", "請提供有效的起迄日期，範圍最多 31 天。" );
        if (counselorId.HasValue && !await database.Counselors.AnyAsync(c => c.Id == counselorId.Value
            && OfficialCounselorCatalog.Names.Contains(c.Name)))
            return InputValidation.Field("counselorId", "請選擇有效的心理師。" );
        var now = DateTime.UtcNow;
        var leadTime = now.AddMinutes(15);
        var slots = database.Slots.AsNoTracking().Where(s => s.IsOpen && s.StartAt > now
            && s.StartAt >= start && s.StartAt < end && OfficialCounselorCatalog.Names.Contains(s.Counselor.Name));
        if (counselorId.HasValue) slots = slots.Where(s => s.CounselorId == counselorId.Value);
        var items = await slots.OrderBy(s => s.StartAt).ThenBy(s => s.CounselorId).Select(s => new {
            s.Id, s.CounselorId, s.StartAt, s.EndAt,
            isAvailable = s.StartAt >= leadTime && !database.Bookings.Any(b => b.SlotId == s.Id && b.Status != BookingStatus.Cancelled)
        }).ToListAsync();
        return Results.Ok(new { items, timeZone = "Asia/Taipei" });
    }

    private static async Task<IResult> CreateBooking(CreateBookingRequest request, BookingDbContext database)
    {
        var errors = InputValidation.Booking(request);
        if (errors.Count > 0) return InputValidation.Errors(errors);
        try
        {
            // PostgreSQL 允許多人同時寫入，所以先鎖住這個時段，再檢查與占用。
            // 其他人搶同一時段、或後台正要關閉它時，會等這筆交易結束才繼續。
            // 唯一索引是最後一道保護，不能只依賴前端顯示的可約狀態。
            await using var transaction = await database.Database.BeginTransactionAsync();
            var slot = await database.LockSlot(request.SlotId).Include(s => s.Counselor).FirstOrDefaultAsync();
            if (slot is null || !OfficialCounselorCatalog.IsOfficial(slot.Counselor.Name))
                return InputValidation.Field("slotId", "找不到選擇的預約時段。" );
            if (!slot.IsOpen || slot.StartAt < DateTime.UtcNow.AddMinutes(15)
                || await database.Bookings.AnyAsync(b => b.SlotId == slot.Id && b.Status != BookingStatus.Cancelled))
                return InputValidation.Conflict("這個時段已無法預約，請重新選擇。" );
            var token = GuestAccess.NewToken();
            var now = ClinicTime.NowForStorage;
            var booking = new Booking {
                Reference = "SU-" + ClinicTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
                Slot = slot, SlotId = slot.Id, Service = request.Service!, Name = request.Name!.Trim(),
                Phone = request.Phone!.Trim(), Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
                ManagementTokenHash = GuestAccess.Hash(token), CreatedAt = now, UpdatedAt = now
            };
            database.Bookings.Add(booking);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Created($"/api/bookings/{booking.Reference}", new {
                booking.Reference, managementToken = token, booking = BookingViews.Guest(booking)
            });
        }
        catch (Exception error) when (DatabaseErrors.IsConflict(error))
        {
            return InputValidation.Conflict("這個時段正在被預約，請重新選擇。" );
        }
    }

    private static Task<Booking?> FindBooking(string reference, BookingDbContext database) =>
        database.Bookings.Include(b => b.Slot).ThenInclude(s => s.Counselor)
            .FirstOrDefaultAsync(b => b.Reference == reference);

    private static async Task<IResult> GetBooking(string reference, HttpRequest request, BookingDbContext database)
    {
        var booking = await FindBooking(reference, database);
        return booking is null || !GuestAccess.IsAllowed(request, booking)
            ? InputValidation.Missing() : Results.Ok(BookingViews.Guest(booking));
    }

    private static async Task<IResult> CancelBooking(string reference, HttpRequest request, BookingDbContext database)
    {
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var booking = await FindBooking(reference, database);
            if (booking is null || !GuestAccess.IsAllowed(request, booking)) return InputValidation.Missing();
            if (booking.Status != BookingStatus.Confirmed || booking.Slot.StartAt <= DateTime.UtcNow)
                return InputValidation.Conflict("這筆預約目前無法取消。" );
            booking.Status = BookingStatus.Cancelled;
            booking.UpdatedAt = ClinicTime.NowForStorage;
            booking.Version++;
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Ok(BookingViews.Guest(booking));
        }
        catch (DbUpdateConcurrencyException) { return InputValidation.Conflict("預約已被更新，請重新讀取。" ); }
        catch (Exception error) when (DatabaseErrors.IsConflict(error)) { return InputValidation.Conflict("預約正在更新，請稍後再試。" ); }
    }

    private static async Task<IResult> GetCalendar(string reference, HttpRequest request, BookingDbContext database)
    {
        var booking = await FindBooking(reference, database);
        if (booking is null || !GuestAccess.IsAllowed(request, booking)) return InputValidation.Missing();
        static string Timestamp(DateTime value) => value.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        // 行事曆不放入姓名、手機或私人管理碼；下載檔只記錄預約時段。
        var calendar = string.Join("\r\n", new[] {
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//Suxin Demo//Counseling Booking//ZH-TW",
            "CALSCALE:GREGORIAN", "BEGIN:VEVENT", "UID:" + booking.Reference + "@suxin.local",
            "DTSTAMP:" + Timestamp(DateTime.UtcNow), "DTSTART:" + Timestamp(booking.Slot.StartAt),
            "DTEND:" + Timestamp(booking.Slot.EndAt), "SUMMARY:舒心諮商預約（展示）",
            "DESCRIPTION:" + ClinicServices.Label(booking.Service) + "／" + booking.Slot.Counselor.Name,
            "STATUS:" + (booking.Status == BookingStatus.Cancelled ? "CANCELLED" : "CONFIRMED"),
            "END:VEVENT", "END:VCALENDAR", ""
        });
        return Results.File(Encoding.UTF8.GetBytes(calendar), "text/calendar; charset=utf-8", $"suxin-{booking.Reference}.ics");
    }
}
