using System.ComponentModel.DataAnnotations;
namespace StudyBuddy.Models;

public class NoSpacesAttribute : ValidationAttribute
{
    public NoSpacesAttribute() : base("{0} cannot contain spaces.") { }
    public override bool IsValid(object? value) => value is not string s || !s.Any(char.IsWhiteSpace);
}

public static class InputText
{
    public static string Clean(string? s) => (s ?? "").Trim();
}