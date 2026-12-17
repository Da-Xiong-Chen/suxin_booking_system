namespace CounselingBooking.Models;

public class Counselor
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Description { get; set; } = "";
    public string Initials { get; set; } = "";
    public string Color { get; set; } = "";
}

public class AvailabilitySlot
{
    public int Id { get; set; }
    public int CounselorId { get; set; }
    public Counselor Counselor { get; set; } = null!;
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public bool IsOpen { get; set; } = true;
}

public class Booking
{
    public int Id { get; set; }
    public string Reference { get; set; } = "";
    public int SlotId { get; set; }
    public AvailabilitySlot Slot { get; set; } = null!;
    public string Service { get; set; } = "";
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string? Email { get; set; }
    public string Status { get; set; } = BookingStatus.Confirmed;
    public string ManagementTokenHash { get; set; } = "";
    public string InternalNotes { get; set; } = "";
    // 用版本號防止兩個管理畫面互相覆蓋修改。
    public int Version { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class BookingStatus
{
    public const string Confirmed = "confirmed";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public static bool IsValid(string? value) => value is Confirmed or Completed or Cancelled;
}

public record ServiceDefinition(string Id, string Name, string Description, int DurationMinutes);

public static class ClinicServices
{
    public static readonly ServiceDefinition[] All = [
        new("individual", "個別諮商", "為自己留一段時間，整理情緒與生活中的課題。", 50),
        new("couple", "伴侶諮商", "一起看見關係中的需求，練習理解與溝通。", 50),
        new("family", "家庭諮商", "為家庭成員的對話，建立更自在的空間。", 50)
    ];
    public static bool IsValid(string? id) => All.Any(s => s.Id == id);
    public static string Label(string id) => All.First(s => s.Id == id).Name;
}
