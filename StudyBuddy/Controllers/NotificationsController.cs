using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
namespace StudyBuddy.Controllers;

[Authorize]
public class NotificationsController(AppDbContext db) : Controller
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<IActionResult> Index()
    {
        var cutoff = DateTime.UtcNow.AddDays(-30);
        await db.Notifications.Where(n => n.UserId == Uid && n.CreatedAt < cutoff).ExecuteDeleteAsync();

        var items = await db.Notifications.Where(n => n.UserId == Uid)
            .OrderByDescending(n => n.Id).Take(50).ToListAsync();
        ViewBag.UnreadIds = items.Where(n => !n.IsRead).Select(n => n.Id).ToHashSet();

        await db.Notifications.Where(n => n.UserId == Uid && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
        return View(items);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Clear()
    {
        await db.Notifications.Where(n => n.UserId == Uid).ExecuteDeleteAsync();
        TempData["Success"] = "Notifications cleared.";
        return RedirectToAction(nameof(Index));
    }
}
