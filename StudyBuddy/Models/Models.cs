using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.RegularExpressions;
namespace StudyBuddy.Models;

public enum SessionKind { Online = 0, Physical = 1 }

// Approved is deliberately 0 (the C# default). It matches the database default,
// so rows that already exist when the column is added are treated as approved members.
public enum MembershipStatus { Approved = 0, Pending = 1, Rejected = 2 }

// Same idea for groups: Approved = 0 so groups that existed before this feature stay public.
// New groups are explicitly set to Pending by the controller.
public enum GroupApproval { Approved = 0, Pending = 1, Rejected = 2 }

public static class Roles
{
    public const string User = "User";
    public const string Admin = "Admin";
}

// Full names: letters (any language), spaces, apostrophes, hyphens and periods. No numbers or other symbols.
public static class NamePattern
{
    public const string Regex = @"^[\p{L}\p{M}][\p{L}\p{M} .'’\-]*\z";
    public const string Message = "Full name can only contain letters, spaces, apostrophes, hyphens and periods (no numbers).";
}

// Group Subject and Topic: letters (any language), numbers and spaces only. No special characters.
public static class GroupTextPattern
{
    public const string Regex = @"^[\p{L}\p{M}\p{Nd} ]+\z";
    public const int DescriptionMax = 50;
}

public class User
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";       // Full Name (display name)
    [MaxLength(12)] public string Username { get; set; } = "";    // unique (case-insensitive), stored exactly as typed, used to log in
    [MaxLength(200)] public string Email { get; set; } = "";
    [MaxLength(300)] public string Bio { get; set; } = "";
    [MaxLength(10)] public string Role { get; set; } = Roles.User;   // "User" or "Admin"
    public string PasswordHash { get; set; } = "";

    // Password reset: only a SHA-256 hash of the one-time token is stored, never the token itself
    [MaxLength(64)] public string? ResetTokenHash { get; set; }
    public DateTime? ResetTokenExpires { get; set; }
}

public class StudyGroup
{
    public int Id { get; set; }
    [MaxLength(100)] public string Subject { get; set; } = "";
    [MaxLength(150)] public string Topic { get; set; } = "";
    public SessionKind SessionType { get; set; } = SessionKind.Online;
    public DateOnly Date { get; set; }
    public TimeOnly Time { get; set; }
    [MaxLength(200)] public string? Location { get; set; }
    [MaxLength(1000)] public string Description { get; set; } = "";
    public GroupApproval ApprovalStatus { get; set; } = GroupApproval.Pending;   // new groups wait for an Admin
    public int CreatorId { get; set; }
    public User Creator { get; set; } = null!;
    public ICollection<GroupMember> Members { get; set; } = new List<GroupMember>();
    public ICollection<ChatMessage> Messages { get; set; } = new List<ChatMessage>();

    [NotMapped] public string SessionLabel => SessionType == SessionKind.Physical ? "Physical Meetup" : "Online";
    [NotMapped] public string When => $"{Date:ddd, MMM d, yyyy} at {Time:h:mm tt}";
    // Only approved members count (Members also holds pending and declined requests)
    [NotMapped] public int ApprovedCount => Members.Count(m => m.Status == MembershipStatus.Approved);
}

public class GroupMember
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int UserId { get; set; }
    public MembershipStatus Status { get; set; } = MembershipStatus.Approved;
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;   // request time while Pending, approval time once Approved
    public StudyGroup Group { get; set; } = null!;
    public User User { get; set; } = null!;
}

public class ChatMessage
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int UserId { get; set; }
    [MaxLength(1000)] public string Content { get; set; } = "";   // the text, or the caption of a photo/video (may be empty for media)
    public DateTime SentAt { get; set; } = DateTime.UtcNow;

    // Optional photo/video. The file lives in App_Data/chat-uploads under this random stored name.
    [MaxLength(60)] public string? AttachmentPath { get; set; }
    [MaxLength(10)] public string? AttachmentType { get; set; }          // "image" or "video"
    [MaxLength(100)] public string? AttachmentName { get; set; }         // original file name, for display only
    [MaxLength(50)] public string? AttachmentContentType { get; set; }   // e.g. image/jpeg

    public StudyGroup Group { get; set; } = null!;
    public User User { get; set; } = null!;
}

// ---------------- View models ----------------
public class RegisterVm
{
    string _name = "";

    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Full name must be 2 to 100 characters.")]
    [RegularExpression(NamePattern.Regex, ErrorMessage = NamePattern.Message)]
    [Display(Name = "Full name")]
    public string Name { get => _name; set => _name = InputText.Clean(value); }   // trimmed on bind

    // Letters (upper or lower case), numbers and underscores. Case is kept exactly as typed.
    // \z (not $) so a trailing newline can't sneak through.
    [Required(ErrorMessage = "Username is required.")]
    [StringLength(12, MinimumLength = 8, ErrorMessage = "Username must be 8 to 12 characters.")]
    [RegularExpression(@"^[A-Za-z0-9_]+\z", ErrorMessage = "Username can only contain letters (A-Z, a-z), numbers and underscores (no spaces).")]
    public string Username { get; set; } = "";

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(200)]
    [NoSpaces]
    [Display(Name = "Email address")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Password is required.")]
    [StringLength(12, MinimumLength = 8, ErrorMessage = "Password must be 8 to 12 characters.")]
    [NoSpaces]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Please confirm your password.")]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    [NoSpaces]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";
}

public class LoginVm
{
    [Required(ErrorMessage = "Username is required.")]
    [StringLength(30, ErrorMessage = "Username can be at most 30 characters.")]
    [NoSpaces]
    public string Username { get; set; } = "";

    [Required(ErrorMessage = "Password is required.")]
    [NoSpaces]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";
}

public class GroupForm : IValidatableObject
{
    string _subject = "", _topic = "", _description = "", _location = "";

    [Required(ErrorMessage = "Subject is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Subject must be 2 to 100 characters.")]
    [RegularExpression(GroupTextPattern.Regex, ErrorMessage = "Subject can only contain letters, numbers and spaces (no special characters).")]
    public string Subject { get => _subject; set => _subject = InputText.Clean(value); }

    [Required(ErrorMessage = "Topic is required.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Topic must be 2 to 150 characters.")]
    [RegularExpression(GroupTextPattern.Regex, ErrorMessage = "Topic can only contain letters, numbers and spaces (no special characters).")]
    public string Topic { get => _topic; set => _topic = InputText.Clean(value); }

    [Display(Name = "Session type")]
    public SessionKind SessionType { get; set; } = SessionKind.Online;

    [Required(ErrorMessage = "Date is required.")]
    [DataType(DataType.Date)]
    public DateOnly? Date { get; set; }

    // The saved start time (24-hour). Validate() fills it in from TimeText + TimeAmPm when the form is posted.
    [DataType(DataType.Time)]
    public TimeOnly? Time { get; set; }

    // What the user typed in the time box ("2:30") and the AM/PM choice, posted as plain text.
    public string? TimeText { get; set; }
    public string? TimeAmPm { get; set; }

    [StringLength(200, ErrorMessage = "Location can be at most 200 characters.")]
    public string Location { get => _location; set => _location = InputText.Clean(value); }

    [Required(ErrorMessage = "Description is required.")]
    [StringLength(GroupTextPattern.DescriptionMax, ErrorMessage = "Description can be at most 50 characters.")]
    public string Description { get => _description; set => _description = InputText.Clean(value); }

    public IEnumerable<ValidationResult> Validate(ValidationContext ctx)
    {
        if (!Enum.IsDefined(SessionType))
            yield return new ValidationResult("Choose Online or Physical Meetup.", new[] { nameof(SessionType) });

        if (SessionType == SessionKind.Physical && Location.Length == 0)
            yield return new ValidationResult("Location is required for a physical meetup.", new[] { nameof(Location) });

        // Time: the typed 12-hour text + AM/PM is the source of truth, so the server never depends on the browser script
        var typed = (TimeText ?? "").Trim();
        if (typed.Length > 0)
        {
            if (TryParse12Hour(typed, TimeAmPm, out var parsed))
                Time = parsed;
            else
            {
                Time = null;
                yield return new ValidationResult(
                    "Enter a time like 2:30 (hours 1 to 12, minutes 00 to 59) and choose AM or PM.", new[] { nameof(Time) });
            }
        }
        else if (Time is null)
        {
            yield return new ValidationResult("Time is required.", new[] { nameof(Time) });
        }

        var now = DateTime.Now;
        if (Date is { } d)
        {
            var today = DateOnly.FromDateTime(now);
            if (d < today)
                yield return new ValidationResult("Date cannot be in the past.", new[] { nameof(Date) });
            else if (d == today && Time is { } t && t < TimeOnly.FromDateTime(now))
                yield return new ValidationResult("That time has already passed today.", new[] { nameof(Time) });
        }
    }

    // Accepts "2:30", "230", "1145" or "2" (meaning 2:00) plus AM or PM
    static bool TryParse12Hour(string text, string? ampm, out TimeOnly time)
    {
        time = default;
        var m = Regex.Match(text, @"^([0-9]{1,2})(?::?([0-9]{2}))?$");
        if (!m.Success) return false;

        var hour = int.Parse(m.Groups[1].Value);
        var minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        if (hour < 1 || hour > 12 || minute > 59) return false;

        bool pm;
        if (string.Equals(ampm, "PM", StringComparison.OrdinalIgnoreCase)) pm = true;
        else if (string.Equals(ampm, "AM", StringComparison.OrdinalIgnoreCase)) pm = false;
        else return false;

        time = new TimeOnly(hour % 12 + (pm ? 12 : 0), minute);   // 12 AM = 00:xx, 12 PM = 12:xx
        return true;
    }
}

// One chat message as the browser sees it. MediaUrl points at the members-only /Groups/Media/{id} action.
public record MessageDto(
    int UserId, string Sender, string Content, DateTime SentAt,
    int Id = 0, string? MediaType = null, string? MediaUrl = null, string? MediaName = null);

public class ChatVm
{
    public int GroupId { get; set; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public int MyId { get; set; }
    public List<MessageDto> Messages { get; set; } = new();
}