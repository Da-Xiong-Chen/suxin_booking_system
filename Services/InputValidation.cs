using System.Net.Mail;
using System.Text.RegularExpressions;
using CounselingBooking.Contracts;
using CounselingBooking.Models;

namespace CounselingBooking.Services;

public static partial class InputValidation
{
    [GeneratedRegex("^09[0-9]{8}$")]
    private static partial Regex MobilePhone();

    public static Dictionary<string, string[]> Booking(CreateBookingRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.SlotId <= 0) errors["slotId"] = ["請選擇預約時段。"];
        if (!ClinicServices.IsValid(request.Service)) errors["service"] = ["請選擇諮商類型。"];
        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > 40 || !IsStorable(name)) errors["name"] = ["請填寫 1 至 40 字的稱呼。"];
        if (!MobilePhone().IsMatch(request.Phone?.Trim() ?? "")) errors["phone"] = ["請填寫 09 開頭的 10 碼手機號碼。"];
        var email = request.Email?.Trim();
        if (!string.IsNullOrEmpty(email) && (email.Length > 120
            || !MailAddress.TryCreate(email, out var address) || address.Address != email))
            errors["email"] = ["請填寫有效的電子郵件，最多 120 字。"];
        if (!request.Consent) errors["consent"] = ["請確認預約資料的使用說明。"];
        return errors;
    }

    public static Dictionary<string, string[]> Update(UpdateBookingRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (!BookingStatus.IsValid(request.Status)) errors["status"] = ["請選擇有效的預約狀態。"];
        if ((request.InternalNotes?.Trim().Length ?? 0) > 1000 || !IsStorable(request.InternalNotes))
            errors["internalNotes"] = ["內部備註最多 1000 字，且不能包含無法儲存的字元。"];
        if (request.Version < 1) errors["version"] = ["缺少資料版本，請重新讀取預約。"];
        return errors;
    }

    // PostgreSQL 的文字欄位不接受 NUL 字元，先在這裡擋下，避免變成伺服器錯誤。
    public static bool IsStorable(string? value) => value?.Contains('\0') != true;

    public static IResult Errors(Dictionary<string, string[]> errors) => Results.ValidationProblem(errors, title: "請檢查填寫內容");
    public static IResult Field(string field, string message) => Errors(new() { [field] = [message] });
    public static IResult Conflict(string message) => Results.Problem(statusCode: 409, title: message);
    public static IResult Missing() => Results.Problem(statusCode: 404, title: "找不到這筆預約，請確認編號與私人管理碼。" );
}
