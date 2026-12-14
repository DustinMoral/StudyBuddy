using System.ComponentModel.DataAnnotations;
namespace StudyBuddy.Models;

public class ForgotPasswordVm
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [NoSpaces]
    [Display(Name = "Email address")]
    public string Email { get; set; } = "";
}

public class ResetPasswordVm
{
    public string Token { get; set; } = "";

    [Required(ErrorMessage = "Enter a new password.")]
    [StringLength(12, MinimumLength = 8, ErrorMessage = "Password must be 8 to 12 characters.")]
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