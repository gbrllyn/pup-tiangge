using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Tiangge.Data;

namespace Tiangge.Models;

public static class Accounts
{
    public static int AccountId(this ClaimsPrincipal principal) =>
        int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    public static string AccountRole(this ClaimsPrincipal principal) => principal.FindFirstValue(ClaimTypes.Role) ?? "guest";
    public static string SessionVersion(this ClaimsPrincipal principal) => principal.FindFirstValue("session_version") ?? "0";

    public static ClaimsPrincipal Principal(this Row account) => new(new ClaimsIdentity(
    [
        new(ClaimTypes.NameIdentifier, account.Id.ToString(CultureInfo.InvariantCulture)),
        new(ClaimTypes.Name, account["first_name"]),
        new(ClaimTypes.Role, account["role"]),
        new("session_version", account["session_version"])
    ], "Cookies"));
}

public class ProfileForm
{
    [Required, StringLength(50), Display(Name = "First name")] public string FirstName { get; set; } = "";
    [Required, StringLength(50), Display(Name = "Last name")] public string LastName { get; set; } = "";
    private string email = "";
    [Required, EmailAddress, StringLength(100)] public string Email { get => email; set => email = value?.Trim() ?? ""; }
}

public sealed class RegisterForm : ProfileForm
{
    [Required, StringLength(72, MinimumLength = 10), DataType(DataType.Password)] public string Password { get; set; } = "";
    [Required, Compare(nameof(Password)), DataType(DataType.Password), Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";
    public bool AcceptTerms { get; set; }
    public string? ReturnUrl { get; set; }
    public Guid RegistrationKey { get; set; }
    public bool Seller { get; set; }
    [Display(Name = "Primary category")] public int? CategoryId { get; set; }
}

public sealed class AdminAccountForm : ProfileForm
{
    [StringLength(72, MinimumLength = 10), DataType(DataType.Password), Display(Name = "New password")]
    public string? NewPassword { get; set; }
}

public sealed class GoogleRegistrationForm
{
    [Required, StringLength(50), Display(Name = "First name")] public string FirstName { get; set; } = "";
    [Required, StringLength(50), Display(Name = "Last name")] public string LastName { get; set; } = "";
    public bool AcceptTerms { get; set; }
}

public sealed class LoginForm
{
    [Required, EmailAddress, StringLength(100)] public string Email { get; set; } = "";
    [Required, StringLength(128), DataType(DataType.Password)] public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}

public class StoreForm
{
    [Required, StringLength(100), Display(Name = "Business name")] public string BusinessName { get; set; } = "";
    [Range(1, int.MaxValue), Display(Name = "Primary category")] public int CategoryId { get; set; }
    [StringLength(2000)] public string? Description { get; set; }
    [StringLength(100), Display(Name = "Public contact information")] public string? Contact { get; set; }
    public IFormFile? Avatar { get; set; }
    public IFormFile? Cover { get; set; }
    [Url, StringLength(500)] public string? Facebook { get; set; }
    [Url, StringLength(500)] public string? Instagram { get; set; }
    [Url, StringLength(500)] public string? TikTok { get; set; }
}

public sealed class ApplicationForm : StoreForm
{
    [StringLength(50), Display(Name = "Permit number")] public string? PermitNumber { get; set; }
    [Display(Name = "Valid from")] public DateOnly? ValidFrom { get; set; }
    [Display(Name = "Valid until")] public DateOnly? ValidUntil { get; set; }
    public IFormFile? Permit { get; set; }
    public bool Draft { get; set; }
}

public sealed class ProductForm
{
    [Range(1, int.MaxValue), Display(Name = "Category")] public int CategoryId { get; set; }
    [Required, StringLength(100)] public string Name { get; set; } = "";
    [Required, StringLength(2000)] public string Description { get; set; } = "";
    [Range(typeof(decimal), "0", "99999999.99")] public decimal Price { get; set; }
    [Required] public string Availability { get; set; } = "available";
    public IFormFile? Image { get; set; }
    public IFormFile[] Gallery { get; set; } = [];
    public bool RemoveImage { get; set; }
    public int[] RemoveGalleryIds { get; set; } = [];
}

public sealed class ScheduleForm
{
    [Range(1, int.MaxValue), Display(Name = "Selling area")] public int AreaId { get; set; }
    [Required, Display(Name = "Selling date")] public DateOnly? SellDate { get; set; }
    [Required, Display(Name = "Start time")] public TimeOnly? StartTime { get; set; }
    [Required, Display(Name = "End time")] public TimeOnly? EndTime { get; set; }
    [Required] public string Status { get; set; } = "scheduled";
    [StringLength(50), Display(Name = "Stall or table")] public string? Stall { get; set; }
    [StringLength(100), Display(Name = "Location note")] public string? Location { get; set; }
    [StringLength(2000)] public string? Announcement { get; set; }
    [Display(Name = "Promotional image")] public IFormFile? Image { get; set; }
    public bool RemoveImage { get; set; }
    public int[] ProductIds { get; set; } = [];
}

public sealed class BrowseFilter
{
    [StringLength(100)] public string? Q { get; set; }
    public int? Category { get; set; }
    public int? Area { get; set; }
    public DateOnly? Date { get; set; }
    public TimeOnly? Time { get; set; }
    [Range(0, 99999999.99)] public decimal? Min { get; set; }
    [Range(0, 99999999.99)] public decimal? Max { get; set; }
    public string? Availability { get; set; }
    public string? Tab { get; set; }
    [Range(1, 100000)] public int Page { get; set; } = 1;
    [Range(1, 48)] public int PageSize { get; set; } = 18;
    public bool Home => string.IsNullOrWhiteSpace(Q) && Category is null && Area is null && Date is null &&
        Time is null && Min is null && Max is null && Availability is null && Tab is null && Page == 1;
}

public sealed class ReportForm
{
    public int SellerId { get; set; }
    public int? ProductId { get; set; }
    public int? ReviewId { get; set; }
    [Required, StringLength(50)] public string Category { get; set; } = "other";
    [Required, StringLength(1000)] public string Reason { get; set; } = "";
}

public sealed class ReviewForm
{
    [Range(1, 5)] public int Rating { get; set; }
    [StringLength(2000)] public string? Comment { get; set; }
}

public sealed class ReferenceForm
{
    [Required, StringLength(100)] public string Name { get; set; } = "";
    [StringLength(30)] public string? ShortName { get; set; }
    [StringLength(1000)] public string? Description { get; set; }
    public bool Active { get; set; } = true;
}

public sealed record SearchPage(BrowseFilter Filter, List<Row> Categories, List<Row> Areas, List<Row> Products,
    List<Row> Sellers, List<Row> Schedules, bool HasMore);
public sealed record SellerPage(Row Seller, List<Row> Products, List<Row> Schedules, List<Row> Reviews,
    List<Row> Socials, List<Row> Transactions, bool Following, bool CanFollow, bool HasQr);
public sealed record SellerDashboard(Row? Store, List<Row> Applications, List<Row> Products, List<Row> Schedules, bool Verified, bool HasQr, int ProductCount = 0, int ScheduleCount = 0);

public static class Display
{
    public static string Label(string text) => text switch
    {
        "temporarily_unavailable" => "Paused", "finished" => "Finished selling",
        "needs_correction" => "Needs corrections", "" => "",
        _ => char.ToUpperInvariant(text[0]) + text[1..].Replace('_', ' ')
    };
    public static string Date(string date) => DateOnly.TryParse(date, out var value) ? value.ToString("MMM d, yyyy") : date;
    public static string Time(string time) => TimeOnly.TryParse(time, out var value) ? value.ToString("h:mm tt") : time;
    public static string Stamp(string time) => DateTime.TryParse(time, out var value) ? value.ToString("MMM d, h:mm tt") : time;
    public static string? Image(string value) => Guid.TryParse(value, out var id) ? "/Media/Image/" + id : null;
}
