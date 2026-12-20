using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Models;
using StudyBuddy.Services;
namespace StudyBuddy.Controllers;

[Authorize(Roles = Roles.Admin)]
public class AdminController(AppDbContext db, ChatMediaStore media, AvatarStore avatars) : Controller
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public async Task<IActionResult> Index()
    {
        var vm = new AdminDashboardVm
        {
            CurrentUserId = Uid,
            TotalUsers = await db.Users.CountAsync(),
            ApprovedGroups = await db.Groups.CountAsync(g => g.ApprovalStatus == GroupApproval.Approved),
            PendingGroups = await db.Groups.CountAsync(g => g.ApprovalStatus == GroupApproval.Pending),

            Pending = await db.Groups.Include(g => g.Creator)
                .Where(g => g.ApprovalStatus == GroupApproval.Pending)
                .OrderBy(g => g.Id).ToListAsync(),

            Groups = await db.Groups.Include(g => g.Creator).Include(g => g.Members)
                .OrderByDescending(g => g.Id).ToListAsync(),

            Users = await db.Users
                .OrderBy(u => u.Role == Roles.Admin ? 0 : 1).ThenBy(u => u.Name)
                .Select(u => new AdminUserRow(
                    u.Id, u.Name, u.Username, u.Email, u.Role,
                    db.Groups.Count(g => g.CreatorId == u.Id),
                    db.Members.Count(m => m.UserId == u.Id && m.Status == MembershipStatus.Approved),
                    u.IsSuspended))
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
        Notify.To(db, g.CreatorId, $"Your group {g.Subject} was approved and is now public.", Url.Action("Details", "Groups", new { id = g.Id }));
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
        Notify.To(db, g.CreatorId, $"Your group {g.Subject} was rejected by an Admin. Open it, edit it and submit it again.", Url.Action("Details", "Groups", new { id = g.Id }));
        await db.SaveChangesAsync();
        TempData["Success"] = $"\"{g.Subject}: {g.Topic}\" was rejected. Its creator can edit it and submit it again.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteGroup(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();

        var files = await db.Messages.Where(m => m.GroupId == id && m.AttachmentPath != null)
            .Select(m => m.AttachmentPath).ToListAsync();

        db.Groups.Remove(g);
        await db.SaveChangesAsync();
        media.Delete(files);

        TempData["Success"] = $"\"{g.Subject}: {g.Topic}\" was deleted.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetRole(int id, string role)
    {
        if (role != Roles.Admin && role != Roles.User) return BadRequest();

        var u = await db.Users.FindAsync(id);
        if (u == null) return NotFound();
        if (u.Id == Uid) { TempData["Error"] = "You can't change your own role."; return RedirectToAction(nameof(Index)); }
        if (u.Role == role) { TempData["Error"] = $"{u.Name} is already {(role == Roles.Admin ? "an Admin" : "a regular user")}."; return RedirectToAction(nameof(Index)); }

        u.Role = role;
        await db.SaveChangesAsync();
        TempData["Success"] = role == Roles.Admin
            ? $"{u.Name} is now an Admin. They need to log in again to see the Admin dashboard."
            : $"{u.Name} is now a regular user.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetSuspended(int id, bool suspend)
    {
        var u = await db.Users.FindAsync(id);
        if (u == null) return NotFound();
        if (u.Id == Uid) { TempData["Error"] = "You can't suspend your own account."; return RedirectToAction(nameof(Index)); }
        if (u.Role == Roles.Admin) { TempData["Error"] = "Administrator accounts can't be suspended. Change the role to User first."; return RedirectToAction(nameof(Index)); }
        if (u.IsSuspended == suspend) { TempData["Error"] = $"{u.Name} is already {(suspend ? "suspended" : "active")}."; return RedirectToAction(nameof(Index)); }

        u.IsSuspended = suspend;
        await db.SaveChangesAsync();
        TempData["Success"] = suspend
            ? $"{u.Name} (@{u.Username}) was suspended. They can't log in until you reactivate the account."
            : $"{u.Name} (@{u.Username}) was reactivated and can log in again.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteUser(int id)
    {
        var u = await db.Users.FindAsync(id);
        if (u == null) return NotFound();
        if (u.Role == Roles.Admin || u.Id == Uid)
        {
            TempData["Error"] = "Administrator accounts can't be deleted. Change the role to User first.";
            return RedirectToAction(nameof(Index));
        }

        await using var tx = await db.Database.BeginTransactionAsync();

        var owned = await db.Groups.Where(g => g.CreatorId == id).ToListAsync();
        var deletedGroupIds = new List<int>();
        var handedOver = 0;
        foreach (var g in owned)
        {
            var next = await db.Members
                .Where(m => m.GroupId == g.Id && m.Status == MembershipStatus.Approved && m.UserId != id && !m.User.IsSuspended)
                .OrderBy(m => m.JoinedAt).ThenBy(m => m.Id)
                .FirstOrDefaultAsync();
            if (next != null)
            {
                g.CreatorId = next.UserId;
                handedOver++;
                Notify.To(db, next.UserId, $"You are now the creator of {g.Subject}. You can remove members and approve join requests.", Url.Action("Details", "Groups", new { id = g.Id }));
            }
            else deletedGroupIds.Add(g.Id);
        }
        await db.SaveChangesAsync();

        var files = await db.Messages
            .Where(m => m.AttachmentPath != null && (m.UserId == id || deletedGroupIds.Contains(m.GroupId)))
            .Select(m => m.AttachmentPath).ToListAsync();

        await db.Messages.Where(m => m.UserId == id).ExecuteDeleteAsync();
        await db.Members.Where(m => m.UserId == id).ExecuteDeleteAsync();
        await db.Groups.Where(g => deletedGroupIds.Contains(g.Id)).ExecuteDeleteAsync();
        await db.Users.Where(x => x.Id == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        media.Delete(files);
        avatars.Delete(u.AvatarPath);

        var message = $"{u.Name} (@{u.Username}) was deleted.";
        if (handedOver > 0) message += $" {handedOver} group(s) passed to the member who joined first.";
        if (deletedGroupIds.Count > 0) message += $" {deletedGroupIds.Count} group(s) with no other active member were deleted.";
        TempData["Success"] = message;
        return RedirectToAction(nameof(Index));
    }
}