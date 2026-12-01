using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Models;
namespace StudyBuddy.Controllers;

[Authorize(Roles = Roles.Admin)]
public class AdminController(AppDbContext db) : Controller
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<IActionResult> Index()
    {
        var vm = new AdminDashboardVm
        {
            TotalUsers = await db.Users.CountAsync(),
            ApprovedGroups = await db.Groups.CountAsync(g => g.ApprovalStatus == GroupApproval.Approved),
            PendingGroups = await db.Groups.CountAsync(g => g.ApprovalStatus == GroupApproval.Pending),

            Pending = await db.Groups.Include(g => g.Creator)
                .Where(g => g.ApprovalStatus == GroupApproval.Pending)
                .OrderBy(g => g.Id).ToListAsync(),                       // oldest request first

            Groups = await db.Groups.Include(g => g.Creator).Include(g => g.Members)
                .OrderByDescending(g => g.Id).ToListAsync(),

            Users = await db.Users
                .OrderBy(u => u.Role == Roles.Admin ? 0 : 1).ThenBy(u => u.Name)
                .Select(u => new AdminUserRow(
                    u.Id, u.Name, u.Username, u.Email, u.Role,
                    db.Groups.Count(g => g.CreatorId == u.Id),
                    db.Members.Count(m => m.UserId == u.Id && m.Status == MembershipStatus.Approved)))
                .ToListAsync()
        };
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveGroup(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.ApprovalStatus != GroupApproval.Pending) { TempData["Error"] = "That group is no longer pending."; return RedirectToAction(nameof(Index)); }

        g.ApprovalStatus = GroupApproval.Approved;
        await db.SaveChangesAsync();
        TempData["Success"] = $"\"{g.Subject}: {g.Topic}\" was approved and is now public.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectGroup(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.ApprovalStatus != GroupApproval.Pending) { TempData["Error"] = "That group is no longer pending."; return RedirectToAction(nameof(Index)); }

        g.ApprovalStatus = GroupApproval.Rejected;
        await db.SaveChangesAsync();
        TempData["Success"] = $"\"{g.Subject}: {g.Topic}\" was rejected. Its creator can edit it and submit it again.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteGroup(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        db.Groups.Remove(g);                    // members, join requests and messages are removed by cascade
        await db.SaveChangesAsync();
        TempData["Success"] = $"\"{g.Subject}: {g.Topic}\" was deleted.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteUser(int id)
    {
        var u = await db.Users.FindAsync(id);
        if (u == null) return NotFound();
        if (u.Role == Roles.Admin || u.Id == Uid)
        {
            TempData["Error"] = "Administrator accounts can't be deleted.";
            return RedirectToAction(nameof(Index));
        }

        // Remove everything that points at this user, in an order the foreign keys allow.
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Messages.Where(m => m.UserId == id).ExecuteDeleteAsync();   // their chat messages
        await db.Members.Where(m => m.UserId == id).ExecuteDeleteAsync();    // their memberships and join requests
        await db.Groups.Where(g => g.CreatorId == id).ExecuteDeleteAsync();  // groups they created (members/messages cascade)
        await db.Users.Where(x => x.Id == id).ExecuteDeleteAsync();
        await tx.CommitAsync();

        TempData["Success"] = $"{u.Name} (@{u.Username}) was deleted.";
        return RedirectToAction(nameof(Index));
    }
}