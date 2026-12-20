using System.ComponentModel.DataAnnotations;
namespace StudyBuddy.Models;

public class ProfileVm
{
    string _name = "", _bio = "";

    [Required(ErrorMessage = "Display name is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Display name must be 2 to 100 characters.")]
    [RegularExpression(NamePattern.Regex, ErrorMessage = "Display name can only contain letters, spaces, apostrophes, hyphens and periods (no numbers).")]
    [Display(Name = "Display name")]
    public string Name { get => _name; set => _name = InputText.Clean(value); }

    [StringLength(300, ErrorMessage = "Bio can be at most 300 characters.")]
    public string Bio { get => _bio; set => _bio = InputText.Clean(value); }
}

public class ChangePasswordVm
{
    [Required(ErrorMessage = "Enter your current password.")]
    [NoSpaces]
    [DataType(DataType.Password)]
    [Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = "";

    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(12, MinimumLength = 8, ErrorMessage = "New password must be 8 to 12 characters.")]
    [NoSpaces]
    [DataType(DataType.Password)]
    [Display(Name = "New password")]
    public string NewPassword { get; set; } = "";

    [Required(ErrorMessage = "Please confirm your new password.")]
    [Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match.")]
    [NoSpaces]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm new password")]
    public string ConfirmNewPassword { get; set; } = "";
}


public record AvatarVm(int UserId, string Name, string? AvatarPath, string Size = "md");

public class EmptyStateVm
{
    public string Icon { get; set; } = "bi-inbox";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string? ActionText { get; set; }
    public string? ActionUrl { get; set; }
    public string? SecondaryText { get; set; }
    public string? SecondaryUrl { get; set; }
}