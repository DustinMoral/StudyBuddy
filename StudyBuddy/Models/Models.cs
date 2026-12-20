using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.RegularExpressions;
namespace StudyBuddy.Models;

public enum SessionKind { Online = 0, Physical = 1 }

public enum MembershipStatus { Approved = 0, Pending = 1, Rejected = 2 }

public enum GroupApproval { Approved = 0, Pending = 1, Rejected = 2 }

public static class Roles
{
    public const string User = "User";
    public const string Admin = "Admin";
}

public static class NamePattern
{
    public const string Regex = @"^[\p{L}\p{M}][\p{L}\p{M} .'’\-]*\z";
    public const string Message = "Full name can only contain letters, spaces, apostrophes, hyphens and periods (no numbers).";
}

public static class GroupTextPattern
{
    public const string Regex = @"^[\p{L}\p{M}\p{Nd} ]+\z";
    public const int DescriptionMax = 50;
}

public static class GroupLimits
{
    public const int Min = 2;
    public const int Max = 20;
}

public class User
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(12)] public string Username { get; set; } = "";
    [MaxLength(200)] public string Email { get; set; } = "";
    [MaxLength(300)] public string Bio { get; set; } = "";
    [MaxLength(10)] public string Role { get; set; } = Roles.User;
    public string PasswordHash { get; set; } = "";

    [MaxLength(64)] public string? ResetTokenHash { get; set; }
    public DateTime? ResetTokenExpires { get; set; }

    public bool IsSuspended { get; set; }

    [MaxLength(60)] public string? AvatarPath { get; set; }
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
    public GroupApproval ApprovalStatus { get; set; } = GroupApproval.Pending;
    public int MaxMembers { get; set; } = GroupLimits.Max;
    public int CreatorId { get; set; }
    public User Creator { get; set; } = null!;
    public ICollection<GroupMember> Members { get; set; } = new List<GroupMember>();
    public ICollection<ChatMessage> Messages { get; set; } = new List<ChatMessage>();

    [NotMapped] public string SessionLabel => SessionType == SessionKind.Physical ? "Physical Meetup" : "Online";
    [NotMapped] public string When => $"{Date:ddd, MMM d, yyyy} at {Time:h:mm tt}";
    [NotMapped] public int ApprovedCount => Members.Count(m => m.Status == MembershipStatus.Approved);
    [NotMapped] public bool IsFull => ApprovedCount >= MaxMembers;

    [NotMapped] public bool StartsSoon
    {
        get
        {
            var diff = Date.ToDateTime(Time) - DateTime.Now;
            return diff.TotalMinutes > 0 && diff.TotalHours < 24;
        }
    }

    [NotMapped] public string StartLabel
    {
        get
        {
            var start = Date.ToDateTime(Time);
            var diff = start - DateTime.Now;
            if (diff.TotalMinutes <= 0) return diff.TotalHours > -3 ? "Happening now" : "Ended";
            if (diff.TotalMinutes < 60) return $"Starts in {(int)Math.Ceiling(diff.TotalMinutes)} min";
            if (diff.TotalHours < 24)
            {
                var hours = (int)diff.TotalHours;
                return $"Starts in {hours} hour{(hours == 1 ? "" : "s")}";
            }
            var days = (start.Date - DateTime.Today).Days;
            if (days == 1) return "Starts tomorrow";
            if (days < 7) return $"Starts in {days} days";
            return "";
        }
    }
}

public class GroupMember
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int UserId { get; set; }
    public MembershipStatus Status { get; set; } = MembershipStatus.Approved;
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public int? LastReadMessageId { get; set; }
    public StudyGroup Group { get; set; } = null!;
    public User User { get; set; } = null!;
}

public class ChatMessage
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int UserId { get; set; }
    [MaxLength(1000)] public string Content { get; set; } = "";
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    public DateTime? EditedAt { get; set; }

    [MaxLength(60)] public string? AttachmentPath { get; set; }
    [MaxLength(10)] public string? AttachmentType { get; set; }
    [MaxLength(100)] public string? AttachmentName { get; set; }
    [MaxLength(50)] public string? AttachmentContentType { get; set; }

    public StudyGroup Group { get; set; } = null!;
    public User User { get; set; } = null!;
}

public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    [MaxLength(300)] public string Text { get; set; } = "";
    [MaxLength(200)] public string? Url { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsRead { get; set; }
    public User User { get; set; } = null!;
}

public class RegisterVm
{
    string _name = "";

    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Full name must be 2 to 100 characters.")]
    [RegularExpression(NamePattern.Regex, ErrorMessage = NamePattern.Message)]
    [Display(Name = "Full name")]
    public string Name { get => _name; set => _name = InputText.Clean(value); }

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

    [Required(ErrorMessage = "Enter how many members the group can have.")]
    [Range(GroupLimits.Min, GroupLimits.Max, ErrorMessage = "The member limit must be between 2 and 20.")]
    [Display(Name = "Maximum members")]
    public int MaxMembers { get; set; } = GroupLimits.Max;

    [Required(ErrorMessage = "Date is required.")]
    [DataType(DataType.Date)]
    public DateOnly? Date { get; set; }

    [DataType(DataType.Time)]
    public TimeOnly? Time { get; set; }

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

        time = new TimeOnly(hour % 12 + (pm ? 12 : 0), minute);
        return true;
    }
}

public record MessageDto(
    int UserId, string Sender, string Content, DateTime SentAt,
    int Id = 0, string? MediaType = null, string? MediaUrl = null, string? MediaName = null, DateTime? EditedAt = null);

public record ChatMemberDto(int Id, string Name, bool IsCreator, bool IsAdmin, string? AvatarPath);

public class ChatVm
{
    public int GroupId { get; set; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public int MyId { get; set; }
    public int MaxMembers { get; set; }
    public bool CanModerate { get; set; }
    public bool IsAdmin { get; set; }
    public bool HasOlder { get; set; }
    public List<MessageDto> Messages { get; set; } = new();
    public List<ChatMemberDto> Members { get; set; } = new();
}