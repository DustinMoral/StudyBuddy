using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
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

public class User
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";       // Full Name (display name)
    [MaxLength(12)] public string Username { get; set; } = "";    // unique (case-insensitive), stored exactly as typed, used to log in
    [MaxLength(200)] public string Email { get; set; } = "";
    [MaxLength(300)] public string Bio { get; set; } = "";
    [MaxLength(10)] public string Role { get; set; } = Roles.User;   // "User" or "Admin"
    public string PasswordHash { get; set; } = "";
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
    [MaxLength(1000)] public string Content { get; set; } = "";
    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    public StudyGroup Group { get; set; } = null!;
    public User User { get; set; } = null!;
}

// ---------------- View models ----------------
public class RegisterVm
{
    string _name = "";

    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Full name must be 2 to 100 characters.")]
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
    public string Subject { get => _subject; set => _subject = InputText.Clean(value); }

    [Required(ErrorMessage = "Topic is required.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Topic must be 2 to 150 characters.")]
    public string Topic { get => _topic; set => _topic = InputText.Clean(value); }

    [Display(Name = "Session type")]
    public SessionKind SessionType { get; set; } = SessionKind.Online;

    [Required(ErrorMessage = "Date is required.")]
    [DataType(DataType.Date)]
    public DateOnly? Date { get; set; }

    [Required(ErrorMessage = "Time is required.")]
    [DataType(DataType.Time)]
    public TimeOnly? Time { get; set; }

    [StringLength(200, ErrorMessage = "Location can be at most 200 characters.")]
    public string Location { get => _location; set => _location = InputText.Clean(value); }

    [Required(ErrorMessage = "Description is required.")]
    [StringLength(1000, ErrorMessage = "Description can be at most 1000 characters.")]
    public string Description { get => _description; set => _description = InputText.Clean(value); }

    public IEnumerable<ValidationResult> Validate(ValidationContext ctx)
    {
        if (!Enum.IsDefined(SessionType))
            yield return new ValidationResult("Choose Online or Physical Meetup.", new[] { nameof(SessionType) });

        if (SessionType == SessionKind.Physical && Location.Length == 0)
            yield return new ValidationResult("Location is required for a physical meetup.", new[] { nameof(Location) });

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
}

public record MessageDto(int UserId, string Sender, string Content, DateTime SentAt);

public class ChatVm
{
    public int GroupId { get; set; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public int MyId { get; set; }
    public List<MessageDto> Messages { get; set; } = new();
}