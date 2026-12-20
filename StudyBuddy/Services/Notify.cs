using StudyBuddy.Data;
using StudyBuddy.Models;
namespace StudyBuddy.Services;

public static class Notify
{
    public static void To(AppDbContext db, int userId, string text, string? url = null)
    {
        if (text.Length > 300) text = text[..300];
        db.Notifications.Add(new Notification { UserId = userId, Text = text, Url = url });
    }
}
