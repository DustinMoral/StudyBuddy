using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Hubs;
using StudyBuddy.Models;
using StudyBuddy.Services;
namespace StudyBuddy.Controllers;

[Authorize]
public class GroupsController(AppDbContext db, ChatMediaStore media, IHubContext<ChatHub> hub) : Controller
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
        ViewBag.IsAdmin = User.IsInRole(Roles.Admin);   // admins join groups directly (no creator approval)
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

    // True when saving this form would actually change something about the group
    static bool HasChanges(StudyGroup g, GroupForm f) =>
        g.Subject != f.Subject || g.Topic != f.Topic || g.SessionType != f.SessionType ||
        g.Date != f.Date!.Value || g.Time != f.Time!.Value ||
        (g.Location ?? "") != (f.SessionType == SessionKind.Physical ? f.Location : "") ||
        g.Description != f.Description;

    // One chat message as the browser sees it (photo/video messages get a members-only URL)
    MessageDto ToDto(ChatMessage m, string sender) => new(
        m.UserId, sender, m.Content, m.SentAt, m.Id,
        m.AttachmentType,
        m.AttachmentPath == null ? null : Url.Action(nameof(Media), "Groups", new { id = m.Id }),
        m.AttachmentName);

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
        // Waiting for an Admin: new groups AND groups sent back after an edit (shown to the creator and to its approved members)
        ViewBag.AwaitingAdmin = mine.Where(g => g.ApprovalStatus == GroupApproval.Pending && approved.Contains(g.Id)).ToList();
        ViewBag.RejectedGroups = mine.Where(g => g.CreatorId == Uid && g.ApprovalStatus == GroupApproval.Rejected).ToList();
        return View(live.Where(g => approved.Contains(g.Id)).ToList());                                            // joined and public
    }

    public async Task<IActionResult> Details(int id)
    {
        var g = await db.Groups.Include(x => x.Creator).Include(x => x.Members).ThenInclude(m => m.User).FirstOrDefaultAsync(x => x.Id == id);
        if (g == null) return NotFound();

        var me = g.Members.FirstOrDefault(m => m.UserId == Uid);
        var owner = g.CreatorId == Uid;
        var admin = User.IsInRole(Roles.Admin);
        var approvedMember = me?.Status == MembershipStatus.Approved;

        // Pending / rejected groups are hidden from everyone except the creator, Admins and the group's own members
        if (g.ApprovalStatus != GroupApproval.Approved && !owner && !admin && !approvedMember) return NotFound();

        ViewBag.IsOwner = owner;
        ViewBag.IsAdmin = admin;
        ViewBag.IsMember = owner || approvedMember;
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
        ViewBag.Live = g.ApprovalStatus == GroupApproval.Approved;   // the page warns that changes need re-approval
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
        if (!ModelState.IsValid)
        {
            ViewBag.Id = id;
            ViewBag.Live = g.ApprovalStatus == GroupApproval.Approved;
            return View(f);
        }

        var wasApproved = g.ApprovalStatus == GroupApproval.Approved;
        var wasRejected = g.ApprovalStatus == GroupApproval.Rejected;
        var changed = HasChanges(g, f);
        Apply(g, f);

        var message = "Study group updated.";
        if (wasRejected)
        {
            g.ApprovalStatus = GroupApproval.Pending;     // a rejected group goes back to the Admin after any save
            message = "Your group was updated and resubmitted for Admin approval.";
        }
        else if (wasApproved && changed)
        {
            g.ApprovalStatus = GroupApproval.Pending;     // a public group must be re-approved after real changes
            message = "Your changes were saved. The group is hidden and chat is paused until an Admin approves it again.";
        }

        await db.SaveChangesAsync();
        TempData["Success"] = message;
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

        // Remember the group's uploaded photos/videos so the files can be removed once the rows are gone
        var files = await db.Messages.Where(m => m.GroupId == id && m.AttachmentPath != null)
            .Select(m => m.AttachmentPath).ToListAsync();

        db.Groups.Remove(g);
        await db.SaveChangesAsync();
        media.Delete(files);

        TempData["Success"] = "Study group deleted.";
        return RedirectToAction(nameof(My));
    }

    // ---------------- Join-request workflow ----------------

    // Students: sends a PENDING request that the group creator must approve.
    // Admins: join immediately (no approval needed).
    // Only possible for approved (public) groups.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestJoin(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null || g.ApprovalStatus != GroupApproval.Approved) return NotFound();
        if (g.CreatorId == Uid) return RedirectToAction(nameof(Details), new { id });

        var m = await db.Members.FirstOrDefaultAsync(x => x.GroupId == id && x.UserId == Uid);

        if (User.IsInRole(Roles.Admin))
        {
            if (m == null)
            {
                db.Members.Add(new GroupMember { GroupId = id, UserId = Uid, Status = MembershipStatus.Approved, JoinedAt = DateTime.UtcNow });
                await db.SaveChangesAsync();
                TempData["Success"] = "You joined the group as an Admin.";
            }
            else if (m.Status != MembershipStatus.Approved)   // an earlier pending or declined request becomes a full membership
            {
                m.Status = MembershipStatus.Approved;
                m.JoinedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
                TempData["Success"] = "You joined the group as an Admin.";
            }
            else TempData["Success"] = "You are already a member of this group.";
            return RedirectToAction(nameof(Details), new { id });
        }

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

    // ---------------- Chat ----------------
    public async Task<IActionResult> Chat(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();

        // Chat only runs while the group is Admin-approved. A group sent back for re-approval pauses its chat.
        if (g.ApprovalStatus != GroupApproval.Approved)
        {
            if (!await CanAccess(id)) return NotFound();
            TempData["Error"] = "Chat is paused until an Admin approves this group.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (!await CanAccess(id))
        {
            var pending = await db.Members.AnyAsync(m => m.GroupId == id && m.UserId == Uid && m.Status == MembershipStatus.Pending);
            TempData["Error"] = pending ? "Your join request is still waiting for approval." : "Join this group to access its chat.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var rows = await db.Messages.Include(m => m.User)
            .Where(m => m.GroupId == id).OrderByDescending(m => m.Id).Take(100).ToListAsync();
        rows.Reverse();
        var msgs = rows.Select(m => ToDto(m, m.User.Name)).ToList();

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

    // Photo / video upload. Members only, approved groups only. The file is checked, saved, stored as a
    // chat message and pushed to everyone in the group through SignalR.
    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(28_000_000)]
    public async Task<IActionResult> Upload(int id, IFormFile? file, string? caption)
    {
        var g = await db.Groups.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.ApprovalStatus }).FirstOrDefaultAsync();
        if (g == null) return NotFound(new { error = "This group no longer exists." });
        if (!await CanAccess(id)) return StatusCode(403, new { error = "You are not an approved member of this group." });
        if (g.ApprovalStatus != GroupApproval.Approved) return BadRequest(new { error = "Chat is paused until an Admin approves this group." });

        if (file == null || file.Length == 0) return BadRequest(new { error = "Choose a photo or video first." });
        caption = (caption ?? "").Trim();
        if (caption.Length > 1000) return BadRequest(new { error = "The caption is too long (max 1000 characters)." });

        var (saved, error) = await media.SaveAsync(file);
        if (saved == null) return BadRequest(new { error });

        var msg = new ChatMessage
        {
            GroupId = id,
            UserId = Uid,
            Content = caption,
            SentAt = DateTime.UtcNow,
            AttachmentPath = saved.StoredName,
            AttachmentType = saved.Kind,
            AttachmentName = saved.OriginalName,
            AttachmentContentType = saved.Mime
        };
        db.Messages.Add(msg);
        try { await db.SaveChangesAsync(); }
        catch
        {
            media.Delete(new[] { saved.StoredName });   // don't leave an orphan file behind
            throw;
        }

        var sender = await db.Users.Where(u => u.Id == Uid).Select(u => u.Name).FirstAsync();
        await hub.Clients.Group($"g{id}").SendAsync("ReceiveMessage", ToDto(msg, sender));
        return Ok(new { ok = true });
    }

    // Serves a chat photo/video. Only people who can use that group's chat get the file; everyone else gets a 404.
    [HttpGet]
    public async Task<IActionResult> Media(int id)
    {
        var m = await db.Messages.AsNoTracking().Where(x => x.Id == id && x.AttachmentPath != null)
            .Select(x => new { x.GroupId, x.AttachmentPath, x.AttachmentContentType }).FirstOrDefaultAsync();
        if (m == null || !await CanAccess(m.GroupId)) return NotFound();

        var path = media.PathFor(m.AttachmentPath!);
        if (!System.IO.File.Exists(path)) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=86400";
        return PhysicalFile(path, m.AttachmentContentType ?? "application/octet-stream", enableRangeProcessing: true);   // range = video seeking
    }

    IActionResult Denied(int id) { TempData["Error"] = "Only the group creator can do that."; return RedirectToAction(nameof(Details), new { id }); }
}