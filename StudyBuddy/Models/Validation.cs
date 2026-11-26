using System.ComponentModel.DataAnnotations;
namespace StudyBuddy.Models;

/// <summary>Fails if the value contains ANY whitespace character (leading, trailing or inside).</summary>
public class NoSpacesAttribute : ValidationAttribute
{
    public NoSpacesAttribute() : base("{0} cannot contain spaces.") { }
    public override bool IsValid(object? value) => value is not string s || !s.Any(char.IsWhiteSpace);
}

public static class InputText
{
    /// <summary>Null-safe trim used by the view-model setters.</summary>
    public static string Clean(string? s) => (s ?? "").Trim();
}