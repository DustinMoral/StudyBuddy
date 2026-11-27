namespace StudyBuddy.Models;

public class ErrorViewModel
{
    public int StatusCode { get; set; } = 500;
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string? RequestId { get; set; }   // short reference to quote to support; not a stack trace
}