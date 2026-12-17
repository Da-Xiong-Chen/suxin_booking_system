using CounselingBooking.Models;

namespace CounselingBooking.Contracts;

// 回應 DTO 明確列出欄位，避免把資料庫中的密碼雜湊或內部備註洩漏到公開端。
public class GuestBookingView
{
    public string Reference { get; set; } = "";
    public string Status { get; set; } = "";
    public string Service { get; set; } = "";
    public string ServiceLabel { get; set; } = "";
    public int CounselorId { get; set; }
    public string CounselorName { get; set; } = "";
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string? Email { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AdminBookingView : GuestBookingView
{
    public int Id { get; set; }
    public string InternalNotes { get; set; } = "";
    public int Version { get; set; }
}

public static class BookingViews
{
    private static T Fill<T>(Booking booking) where T : GuestBookingView, new() => new() {
        Reference = booking.Reference, Status = booking.Status,
        Service = booking.Service, ServiceLabel = ClinicServices.Label(booking.Service),
        CounselorId = booking.Slot.CounselorId, CounselorName = booking.Slot.Counselor.Name,
        StartAt = booking.Slot.StartAt, EndAt = booking.Slot.EndAt,
        Name = booking.Name, Phone = booking.Phone, Email = booking.Email,
        CreatedAt = booking.CreatedAt, UpdatedAt = booking.UpdatedAt
    };

    public static GuestBookingView Guest(Booking booking) => Fill<GuestBookingView>(booking);
    public static AdminBookingView Admin(Booking booking)
    {
        var view = Fill<AdminBookingView>(booking);
        view.Id = booking.Id; view.InternalNotes = booking.InternalNotes; view.Version = booking.Version;
        return view;
    }
}
