namespace CounselingBooking.Contracts;

// 只接收訪客可填寫的欄位；狀態、編號、時間與私人管理碼由後端產生。
public record CreateBookingRequest(int SlotId, string? Service, string? Name, string? Phone,
    string? Email, bool Consent);
public record LoginRequest(string? Username, string? Password);
public record UpdateBookingRequest(string? Status, string? InternalNotes, int Version);
public record CreateSlotRequest(int CounselorId, string? Date, string? Time);
public record UpdateSlotRequest(bool? IsOpen);
