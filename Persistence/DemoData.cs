using CounselingBooking.Models;
using CounselingBooking.Services;
using Microsoft.EntityFrameworkCore;

namespace CounselingBooking.Persistence;

public static class DemoData
{
    // 與後台新增時段、前台日曆的上限一致。
    private const int OpenDays = 90;

    public static async Task InitializeAsync(BookingDbContext database)
    {
        await database.Database.EnsureCreatedAsync();
        await using var transaction = await database.Database.BeginTransactionAsync();
        var existingCounselors = await database.Counselors.ToListAsync();
        var newCounselors = new List<Counselor>();
        foreach (var profile in OfficialCounselorCatalog.All)
        {
            var counselor = existingCounselors.FirstOrDefault(c => c.Name == profile.Name);
            if (counselor is null)
            {
                counselor = new Counselor { Name = profile.Name };
                database.Counselors.Add(counselor);
                newCounselors.Add(counselor);
            }
            counselor.Initials = profile.Initials;
            counselor.Color = profile.Color;
            counselor.Specialty = profile.Specialty;
            counselor.Description = profile.Description;
        }
        // 不更名或刪除舊版 A/B/C：既有預約仍透過原 ID 保留原心理師名稱。
        await database.SaveChangesAsync();
        for (var offset = 1; offset <= OpenDays; offset++)
        {
            var date = ClinicTime.Today.AddDays(offset);
            if (date.DayOfWeek == DayOfWeek.Sunday) continue;
            var hours = date.DayOfWeek == DayOfWeek.Saturday ? new[] { 11, 14, 17 } : new[] { 14, 17, 19 };
            // 只替新加入的人員建立展示時段；重啟不重複播種、不重新開放已關閉的時段。
            foreach (var counselor in newCounselors)
            foreach (var hour in hours)
            {
                var start = ClinicTime.Utc(date, new TimeOnly(hour, 0));
                database.Slots.Add(new AvailabilitySlot { CounselorId = counselor.Id, StartAt = start, EndAt = start.AddMinutes(50) });
            }
        }
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
