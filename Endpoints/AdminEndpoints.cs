using System.Globalization;
using System.Security.Claims;
using CounselingBooking.Contracts;
using CounselingBooking.Models;
using CounselingBooking.Persistence;
using CounselingBooking.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace CounselingBooking.Endpoints;

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/admin/login", Login).AddEndpointFilter<AdminCsrfFilter>().RequireRateLimiting("login");
        var admin = routes.MapGroup("/api/admin").RequireAuthorization().AddEndpointFilter<AdminCsrfFilter>();
        admin.MapPost("/logout", async (HttpContext context) => {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new { authenticated = false });
        });
        admin.MapGet("/bookings", GetBookings);
        admin.MapPatch("/bookings/{reference}", UpdateBooking);
        admin.MapGet("/slots", GetSlots);
        admin.MapPost("/slots", CreateSlot);
        admin.MapPatch("/slots/{id:int}", UpdateSlot);
    }

    private static async Task<IResult> Login(LoginRequest request, HttpContext context, AdminCredentials credentials)
    {
        if (!credentials.Verify(request.Username, request.Password))
            return Results.Problem(statusCode: 401, title: "帳號或密碼不正確。" );
        var identity = new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.NameIdentifier, "admin")
        }, CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = false });
        return Results.Ok(new { authenticated = true, username = "admin" });
    }

    private static async Task<IResult> GetBookings(BookingDbContext database, string? status,
        string? search, string? from, string? to, int? counselorId)
    {
        if (!string.IsNullOrEmpty(status) && !BookingStatus.IsValid(status))
            return InputValidation.Field("status", "請選擇有效的預約狀態。" );
        if ((search?.Trim().Length ?? 0) > 100 || !InputValidation.IsStorable(search)) return InputValidation.Field("search", "搜尋文字最多 100 字。" );
        if (counselorId.HasValue && !await database.Counselors.AnyAsync(c => c.Id == counselorId.Value))
            return InputValidation.Field("counselorId", "請選擇有效的心理師。" );
        var first = default(DateOnly); var last = default(DateOnly);
        if (!string.IsNullOrEmpty(from) && !ClinicTime.TryDate(from, out first))
            return InputValidation.Field("from", "開始日期格式應為 yyyy-MM-dd。" );
        if (!string.IsNullOrEmpty(to) && (!ClinicTime.TryDate(to, out last) || last.Year == 9999))
            return InputValidation.Field("to", "結束日期格式應為 yyyy-MM-dd。" );
        if (!string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(to) && last < first)
            return InputValidation.Field("to", "結束日期不能早於開始日期。" );

        var summary = new {
            total = await database.Bookings.CountAsync(),
            confirmed = await database.Bookings.CountAsync(b => b.Status == BookingStatus.Confirmed),
            completed = await database.Bookings.CountAsync(b => b.Status == BookingStatus.Completed),
            cancelled = await database.Bookings.CountAsync(b => b.Status == BookingStatus.Cancelled)
        };
        var query = database.Bookings.AsNoTracking().Include(b => b.Slot).ThenInclude(s => s.Counselor).AsQueryable();
        if (!string.IsNullOrEmpty(status)) query = query.Where(b => b.Status == status);
        if (counselorId.HasValue) query = query.Where(b => b.Slot.CounselorId == counselorId.Value);
        if (!string.IsNullOrEmpty(from)) {
            var start = ClinicTime.Utc(first, TimeOnly.MinValue);
            query = query.Where(b => b.Slot.StartAt >= start);
        }
        if (!string.IsNullOrEmpty(to)) {
            var end = ClinicTime.Utc(last.AddDays(1), TimeOnly.MinValue);
            query = query.Where(b => b.Slot.StartAt < end);
        }
        if (!string.IsNullOrWhiteSpace(search)) {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(b => b.Reference.ToLower().Contains(term)
                || b.Name.ToLower().Contains(term) || b.Phone.Contains(term));
        }
        var bookings = await query.OrderBy(b => b.Slot.StartAt).ThenBy(b => b.Id).ToListAsync();
        return Results.Ok(new { items = bookings.Select(BookingViews.Admin), summary, filteredCount = bookings.Count });
    }

    private static async Task<IResult> UpdateBooking(string reference, UpdateBookingRequest request, BookingDbContext database)
    {
        var errors = InputValidation.Update(request);
        if (errors.Count > 0) return InputValidation.Errors(errors);
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var booking = await database.Bookings.Include(b => b.Slot).ThenInclude(s => s.Counselor)
                .FirstOrDefaultAsync(b => b.Reference == reference);
            if (booking is null) return Results.Problem(statusCode: 404, title: "找不到這筆預約。" );
            if (booking.Version != request.Version) return InputValidation.Conflict("預約已被其他操作更新，請重新讀取。" );
            if (booking.Status != BookingStatus.Confirmed && request.Status != booking.Status)
                return InputValidation.Conflict("已完成或已取消的預約不能變更狀態。" );
            if (request.Status == BookingStatus.Completed && booking.Status == BookingStatus.Confirmed
                && booking.Slot.StartAt > DateTime.UtcNow)
                return InputValidation.Conflict("預約尚未開始，現在無法標示為完成。" );
            booking.Status = request.Status!;
            booking.InternalNotes = request.InternalNotes?.Trim() ?? "";
            booking.UpdatedAt = ClinicTime.NowForStorage;
            booking.Version++;
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Ok(BookingViews.Admin(booking));
        }
        catch (DbUpdateConcurrencyException) { return InputValidation.Conflict("預約已被更新，請重新讀取。" ); }
        catch (Exception error) when (DatabaseErrors.IsConflict(error)) { return InputValidation.Conflict("預約正在更新，請稍後再試。" ); }
    }

    private static async Task<IResult> GetSlots(BookingDbContext database, string? from, string? to, int? counselorId)
    {
        if (!ClinicTime.TryRange(from, to, out var start, out var end))
            return InputValidation.Field("date", "請提供有效的起迄日期，範圍最多 31 天。" );
        if (counselorId.HasValue && !await database.Counselors.AnyAsync(c => c.Id == counselorId.Value
            && OfficialCounselorCatalog.Names.Contains(c.Name)))
            return InputValidation.Field("counselorId", "請選擇有效的心理師。" );
        var query = database.Slots.AsNoTracking().Where(s => s.StartAt >= start && s.StartAt < end
            && OfficialCounselorCatalog.Names.Contains(s.Counselor.Name));
        if (counselorId.HasValue) query = query.Where(s => s.CounselorId == counselorId.Value);
        var items = await query.OrderBy(s => s.StartAt).ThenBy(s => s.CounselorId).Select(s => new {
            s.Id, s.CounselorId, counselorName = s.Counselor.Name, s.StartAt, s.EndAt, s.IsOpen,
            isBooked = database.Bookings.Any(b => b.SlotId == s.Id && b.Status != BookingStatus.Cancelled)
        }).ToListAsync();
        return Results.Ok(new { items, timeZone = "Asia/Taipei" });
    }

    private static async Task<IResult> CreateSlot(CreateSlotRequest request, BookingDbContext database)
    {
        if (!ClinicTime.TryDate(request.Date, out var date) || !ClinicTime.TryTime(request.Time, out var time)
            || date < ClinicTime.Today || date > ClinicTime.Today.AddDays(90) || !ClinicTime.IsOpeningHour(date, time))
            return InputValidation.Field("date", "請選擇未來 90 天內的整點：週一至五 13–20 時、週六 10–19 時，週日不開放。" );
        var start = ClinicTime.Utc(date, time);
        if (start < DateTime.UtcNow.AddMinutes(15)) return InputValidation.Field("time", "新時段至少需要在 15 分鐘後開始。" );
        var counselor = await database.Counselors.FirstOrDefaultAsync(c => c.Id == request.CounselorId
            && OfficialCounselorCatalog.Names.Contains(c.Name));
        if (counselor is null) return InputValidation.Field("counselorId", "請選擇有效的心理師。" );
        try
        {
            var slot = new AvailabilitySlot { Counselor = counselor, CounselorId = counselor.Id,
                StartAt = start, EndAt = start.AddMinutes(50) };
            database.Slots.Add(slot);
            await database.SaveChangesAsync();
            return Results.Created($"/api/admin/slots/{slot.Id}", SlotView(slot, false));
        }
        catch (Exception error) when (DatabaseErrors.IsConflict(error))
        {
            return InputValidation.Conflict("這位心理師在相同時間已有時段。" );
        }
    }

    private static async Task<IResult> UpdateSlot(int id, UpdateSlotRequest request, BookingDbContext database)
    {
        if (!request.IsOpen.HasValue) return InputValidation.Field("isOpen", "請提供時段是否開放。" );
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var slot = await database.LockSlot(id).Include(s => s.Counselor).FirstOrDefaultAsync();
            if (slot is null) return Results.Problem(statusCode: 404, title: "找不到這個時段。" );
            if (slot.StartAt <= DateTime.UtcNow) return InputValidation.Conflict("已開始的時段不能修改。" );
            var isBooked = await database.Bookings.AnyAsync(b => b.SlotId == id && b.Status != BookingStatus.Cancelled);
            if (!request.IsOpen.Value && isBooked) return InputValidation.Conflict("此時段已有有效預約，請先處理預約再關閉。" );
            slot.IsOpen = request.IsOpen.Value;
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.Ok(SlotView(slot, isBooked));
        }
        catch (Exception error) when (DatabaseErrors.IsConflict(error))
        {
            return InputValidation.Conflict("時段正在更新，請稍後再試。" );
        }
    }

    private static object SlotView(AvailabilitySlot slot, bool isBooked) => new {
        slot.Id, slot.CounselorId, counselorName = slot.Counselor.Name,
        slot.StartAt, slot.EndAt, slot.IsOpen, isBooked
    };
}
