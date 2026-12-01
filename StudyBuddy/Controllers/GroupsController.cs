using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Models;
namespace StudyBuddy.Controllers;

[Authorize]
public class GroupsController(AppDbContext db) : Controller
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    IQueryable<StudyGroup> Query() => db.Groups.Include(g => g.Creator).Include(g => g.Members);

    // Approved member OR the group creator
    async Task<bool> CanAccess(int gid) =>
        await db.Members.AnyAsync(m => m.GroupId == gid && m.UserId == Uid && m.Status == MembershipStatus.Approved)
        || await db.Groups.AnyAsync(g => g.Id == gid && g.CreatorId == Uid);

    // Data the cards need: my approved groups, my pending requests, my id, and requests waiting for ME to review
    async Task LoadMine()
    {
        var rows = await db.Members.Where(m => m.UserId == Uid).Select(m => new { m.GroupId, m.Status }).ToListAsync();
        ViewBag.MyIds = rows.Where(r => r.Status == MembershipStatus.Approved).Select(r => r.GroupId).ToHashSet();
        ViewBag.PendingIds = rows.Where(r => r.Status == MembershipStatus.Pending).Select(r => r.GroupId).ToHashSet();
        ViewBag.Uid = Uid;
        ViewBag.RequestsForMe = await db.Members.CountAsync(m => m.Status == MembershipStatus.Pending && m.Group.CreatorId == Uid);
    }

    static void Apply(StudyGroup g, GroupForm f)
    {
        g.Subject = f.Subject;
        g.Topic = f.Topic;
        g.SessionType = f.SessionType;
        g.Date = f.Date!.Value;
        g.Time = f.Time!.Value;
        g.Location = f.SessionType == SessionKind.Physical ? f.Location : null;   // Online groups never keep a location
        g.Description = f.Description;
    }

    // PUBLIC list: only groups an Admin has approved. Search (keyword) + subject filter.
    // LIKE is case-insensitive in SQLite; %, _ and \ typed by the user are escaped.
    public async Task<IActionResult> Index(string? q, string? subject)
    {
        q = q?.Trim();
        subject = subject?.Trim();

        var query = Query().Where(g => g.ApprovalStatus == GroupApproval.Approved);
        if (!string.IsNullOrEmpty(q))
        {
            var pattern = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(g =>
                EF.Functions.Like(g.Subject, pattern, "\\") ||
                EF.Functions.Like(g.Topic, pattern, "\\") ||
                (g.Location != null && EF.Functions.Like(g.Location, pattern, "\\")));
        }
        if (!string.IsNullOrEmpty(subject)) query = query.Where(g => g.Subject == subject);

        await LoadMine();
        ViewBag.Q = q ?? "";
        ViewBag.Subject = subject ?? "";
        ViewBag.Subjects = await db.Groups.Where(g => g.ApprovalStatus == GroupApproval.Approved)
            .Select(g => g.Subject).Distinct().OrderBy(s => s).ToListAsync();
        ViewBag.Total = await db.Groups.CountAsync(g => g.ApprovalStatus == GroupApproval.Approved);
        return View(await query.OrderByDescending(g => g.Id).ToListAsync());
    }

    public async Task<IActionResult> My()
    {
        await LoadMine();
        var approved = (HashSet<int>)ViewBag.MyIds;
        var pending = (HashSet<int>)ViewBag.PendingIds;

        var mine = await Query()
            .Where(g => g.Members.Any(m => m.UserId == Uid && m.Status != MembershipStatus.Rejected))
            .OrderByDescending(g => g.Id).ToListAsync();

        var live = mine.Where(g => g.ApprovalStatus == GroupApproval.Approved).ToList();
        ViewBag.Requested = live.Where(g => pending.Contains(g.Id)).ToList();                                     // waiting for the creator
        ViewBag.AwaitingAdmin = mine.Where(g => g.CreatorId == Uid && g.ApprovalStatus == GroupApproval.Pending).ToList();   // waiting for an Admin
        ViewBag.RejectedGroups = mine.Where(g => g.CreatorId == Uid && g.ApprovalStatus == GroupApproval.Rejected).ToList();
        return View(live.Where(g => approved.Contains(g.Id)).ToList());                                            // joined and public
    }

    public async Task<IActionResult> Details(int id)
    {
        var g = await db.Groups.Include(x => x.Creator).Include(x => x.Members).ThenInclude(m => m.User).FirstOrDefaultAsync(x => x.Id == id);
        if (g == null) return NotFound();

        var owner = g.CreatorId == Uid;
        var admin = User.IsInRole(Roles.Admin);
        // Pending / rejected groups are hidden from everyone except the creator and Admins
        if (g.ApprovalStatus != GroupApproval.Approved && !owner && !admin) return NotFound();

        var me = g.Members.FirstOrDefault(m => m.UserId == Uid);
        ViewBag.IsOwner = owner;
        ViewBag.IsAdmin = admin;
        ViewBag.IsMember = owner || me?.Status == MembershipStatus.Approved;
        ViewBag.MyStatus = owner ? "Approved" : (me?.Status.ToString() ?? "None");   // Approved | Pending | Rejected | None
        return View(g);
    }

    [HttpGet] public IActionResult Create() => View(new GroupForm());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(GroupForm f)
    {
        if (!ModelState.IsValid) return View(f);
        var g = new StudyGroup { CreatorId = Uid, ApprovalStatus = GroupApproval.Pending };   // must be approved by an Admin first
        Apply(g, f);
        g.Members.Add(new GroupMember { UserId = Uid, Status = MembershipStatus.Approved });   // creator is auto-approved
        db.Groups.Add(g);
        await db.SaveChangesAsync();
        TempData["Success"] = "Your group was submitted. It will appear publicly once an Admin approves it.";
        return RedirectToAction(nameof(My));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);
        ViewBag.Id = id;
        return View(new GroupForm
        {
            Subject = g.Subject,
            Topic = g.Topic,
            SessionType = g.SessionType,
            Date = g.Date,
            Time = g.Time,
            Location = g.Location ?? "",
            Description = g.Description
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, GroupForm f)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);
        if (!ModelState.IsValid) { ViewBag.Id = id; return View(f); }
        Apply(g, f);

        // Editing a rejected group sends it back to the Admin for another look
        var resubmitted = g.ApprovalStatus == GroupApproval.Rejected;
        if (resubmitted) g.ApprovalStatus = GroupApproval.Pending;

        await db.SaveChangesAsync();
        TempData["Success"] = resubmitted ? "Your group was updated and resubmitted for Admin approval." : "Study group updated.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Delete(int id)
    {
        var g = await Query().FirstOrDefaultAsync(x => x.Id == id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);
        return View(g);
    }

    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);
        db.Groups.Remove(g);
        await db.SaveChangesAsync();
        TempData["Success"] = "Study group deleted.";
        return RedirectToAction(nameof(My));
    }

    // ---------------- Join-request workflow ----------------

    // Sends a PENDING request. Nobody joins automatically. Only possible for approved (public) groups.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestJoin(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null || g.ApprovalStatus != GroupApproval.Approved) return NotFound();
        if (g.CreatorId == Uid) return RedirectToAction(nameof(Details), new { id });

        var m = await db.Members.FirstOrDefaultAsync(x => x.GroupId == id && x.UserId == Uid);
        if (m == null)
        {
            db.Members.Add(new GroupMember { GroupId = id, UserId = Uid, Status = MembershipStatus.Pending, JoinedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            TempData["Success"] = "Request sent. The group creator will review it.";
        }
        else if (m.Status == MembershipStatus.Approved) TempData["Success"] = "You are already a member of this group.";
        else if (m.Status == MembershipStatus.Pending) TempData["Success"] = "Your request is already waiting for approval.";
        else   // previously declined: allow a fresh request
        {
            m.Status = MembershipStatus.Pending;
            m.JoinedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            TempData["Success"] = "Request sent again. The group creator will review it.";
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelRequest(int id)
    {
        var m = await db.Members.FirstOrDefaultAsync(x => x.GroupId == id && x.UserId == Uid && x.Status == MembershipStatus.Pending);
        if (m != null)
        {
            db.Members.Remove(m);
            await db.SaveChangesAsync();
            TempData["Success"] = "Your join request was cancelled.";
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    // Creator only: approve a pending join request (id = group id, requestId = membership row id)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, int requestId)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);

        var r = await db.Members.Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == requestId && m.GroupId == id && m.Status == MembershipStatus.Pending);
        if (r == null) { TempData["Error"] = "That request no longer exists or was already handled."; return RedirectToAction(nameof(Details), new { id }); }

        r.Status = MembershipStatus.Approved;
        r.JoinedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        TempData["Success"] = $"{r.User.Name} was approved and can now use the group chat.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // Creator only: decline a pending join request
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Decline(int id, int requestId)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);

        var r = await db.Members.Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == requestId && m.GroupId == id && m.Status == MembershipStatus.Pending);
        if (r == null) { TempData["Error"] = "That request no longer exists or was already handled."; return RedirectToAction(nameof(Details), new { id }); }

        r.Status = MembershipStatus.Rejected;
        await db.SaveChangesAsync();
        TempData["Success"] = $"{r.User.Name}'s request was declined.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Leave(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId == Uid) { TempData["Error"] = "The creator can't leave the group. Delete it instead."; return RedirectToAction(nameof(Details), new { id }); }

        var m = await db.Members.FirstOrDefaultAsync(x => x.GroupId == id && x.UserId == Uid && x.Status == MembershipStatus.Approved);
        if (m == null) { TempData["Error"] = "You are not a member of this group."; return RedirectToAction(nameof(Details), new { id }); }

        db.Members.Remove(m);
        await db.SaveChangesAsync();
        TempData["Success"] = "You left the group.";
        return RedirectToAction(nameof(My));
    }

    public async Task<IActionResult> Chat(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();

        // Chat only exists once an Admin has approved the group
        if (g.ApprovalStatus != GroupApproval.Approved)
        {
            if (g.CreatorId != Uid) return NotFound();
            TempData["Error"] = "Chat will be available once an Admin approves this group.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (!await CanAccess(id))
        {
            var pending = await db.Members.AnyAsync(m => m.GroupId == id && m.UserId == Uid && m.Status == MembershipStatus.Pending);
            TempData["Error"] = pending ? "Your join request is still waiting for approval." : "Request to join this group to access its chat.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var msgs = await db.Messages.Where(m => m.GroupId == id).OrderByDescending(m => m.Id).Take(100)
            .Select(m => new MessageDto(m.UserId, m.User.Name, m.Content, m.SentAt)).ToListAsync();
        msgs.Reverse();
        var where = g.SessionType == SessionKind.Physical ? $"{g.SessionLabel} at {g.Location}" : g.SessionLabel;
        return View(new ChatVm
        {
            GroupId = id,
            Title = $"{g.Subject}: {g.Topic}",
            Subtitle = $"{where}, {g.When}",
            MyId = Uid,
            Messages = msgs
        });
    }

    IActionResult Denied(int id) { TempData["Error"] = "Only the group creator can do that."; return RedirectToAction(nameof(Details), new { id }); }
}