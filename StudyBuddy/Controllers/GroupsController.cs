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

    const int PageSize = 9;
    const int ChatPageSize = 100;
    const int OlderPageSize = 50;

    async Task<int> LatestMessageId(int gid) =>
        await db.Messages.Where(m => m.GroupId == gid).MaxAsync(m => (int?)m.Id) ?? 0;

    Task<int> ApprovedCount(int gid) =>
        db.Members.CountAsync(m => m.GroupId == gid && m.Status == MembershipStatus.Approved);

    
    async Task<bool> CanAccess(int gid) =>
        await db.Members.AnyAsync(m => m.GroupId == gid && m.UserId == Uid && m.Status == MembershipStatus.Approved)
        || await db.Groups.AnyAsync(g => g.Id == gid && g.CreatorId == Uid);

    
    async Task LoadMine()
    {
        var rows = await db.Members.Where(m => m.UserId == Uid).Select(m => new { m.GroupId, m.Status }).ToListAsync();
        ViewBag.MyIds = rows.Where(r => r.Status == MembershipStatus.Approved).Select(r => r.GroupId).ToHashSet();
        ViewBag.PendingIds = rows.Where(r => r.Status == MembershipStatus.Pending).Select(r => r.GroupId).ToHashSet();
        ViewBag.Uid = Uid;
        ViewBag.IsAdmin = User.IsInRole(Roles.Admin);
        var unread = await db.Members.Where(m => m.UserId == Uid && m.Status == MembershipStatus.Approved)
            .Select(m => new
            {
                m.GroupId,
                Count = db.Messages.Count(x => x.GroupId == m.GroupId && x.UserId != Uid && x.Id > (m.LastReadMessageId ?? 0))
            }).ToListAsync();
        ViewBag.Unread = unread.Where(u => u.Count > 0).ToDictionary(u => u.GroupId, u => u.Count);
        ViewBag.RequestsForMe = await db.Members.CountAsync(m => m.Status == MembershipStatus.Pending && m.Group.CreatorId == Uid);
    }

    static void Apply(StudyGroup g, GroupForm f)
    {
        g.Subject = f.Subject;
        g.Topic = f.Topic;
        g.SessionType = f.SessionType;
        g.Date = f.Date!.Value;
        g.Time = f.Time!.Value;
        g.Location = f.SessionType == SessionKind.Physical ? f.Location : null;
        g.Description = f.Description;
        g.MaxMembers = f.MaxMembers;
    }

    
    static bool HasChanges(StudyGroup g, GroupForm f) =>
        g.Subject != f.Subject || g.Topic != f.Topic || g.SessionType != f.SessionType ||
        g.Date != f.Date!.Value || g.Time != f.Time!.Value ||
        (g.Location ?? "") != (f.SessionType == SessionKind.Physical ? f.Location : "") ||
        g.Description != f.Description;

    
    MessageDto ToDto(ChatMessage m, string sender) => new(
        m.UserId, sender, m.Content, m.SentAt, m.Id,
        m.AttachmentType,
        m.AttachmentPath == null ? null : Url.Action(nameof(Media), "Groups", new { id = m.Id }),
        m.AttachmentName,
        m.EditedAt);

    
    public async Task<IActionResult> Index(string? q, string? subject, string? type, string? period, string? open, int page = 1)
    {
        q = q?.Trim();
        subject = subject?.Trim();
        type = type == "Online" || type == "Physical" ? type : "";
        period = period is "upcoming" or "today" or "week" or "past" ? period : "";
        var onlyOpen = open == "1";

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

        if (type == "Online") query = query.Where(g => g.SessionType == SessionKind.Online);
        else if (type == "Physical") query = query.Where(g => g.SessionType == SessionKind.Physical);

        var today = DateOnly.FromDateTime(DateTime.Now);
        var weekEnd = today.AddDays(6);
        switch (period)
        {
            case "upcoming": query = query.Where(g => g.Date >= today); break;
            case "today": query = query.Where(g => g.Date == today); break;
            case "week": query = query.Where(g => g.Date >= today && g.Date <= weekEnd); break;
            case "past": query = query.Where(g => g.Date < today); break;
        }

        if (onlyOpen)
            query = query.Where(g => g.Members.Count(m => m.Status == MembershipStatus.Approved) < g.MaxMembers);

        var filteredCount = await query.CountAsync();
        var pages = Math.Max(1, (int)Math.Ceiling(filteredCount / (double)PageSize));
        page = Math.Clamp(page, 1, pages);

        await LoadMine();
        ViewBag.Q = q ?? "";
        ViewBag.Subject = subject ?? "";
        ViewBag.Type = type;
        ViewBag.Period = period;
        ViewBag.Open = onlyOpen;
        ViewBag.Page = page;
        ViewBag.Pages = pages;
        ViewBag.FilteredCount = filteredCount;
        ViewBag.Subjects = await db.Groups.Where(g => g.ApprovalStatus == GroupApproval.Approved)
            .Select(g => g.Subject).Distinct().OrderBy(s => s).ToListAsync();
        ViewBag.Total = await db.Groups.CountAsync(g => g.ApprovalStatus == GroupApproval.Approved);
        return View(await query.OrderByDescending(g => g.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync());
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
        ViewBag.Requested = live.Where(g => pending.Contains(g.Id)).ToList();
        ViewBag.AwaitingAdmin = mine.Where(g => g.ApprovalStatus == GroupApproval.Pending && approved.Contains(g.Id)).ToList();
        ViewBag.RejectedGroups = mine.Where(g => g.CreatorId == Uid && g.ApprovalStatus == GroupApproval.Rejected).ToList();
        return View(live.Where(g => approved.Contains(g.Id)).ToList());
    }

    public async Task<IActionResult> Details(int id)
    {
        var g = await db.Groups.Include(x => x.Creator).Include(x => x.Members).ThenInclude(m => m.User).FirstOrDefaultAsync(x => x.Id == id);
        if (g == null) return NotFound();

        var me = g.Members.FirstOrDefault(m => m.UserId == Uid);
        var owner = g.CreatorId == Uid;
        var admin = User.IsInRole(Roles.Admin);
        var approvedMember = me?.Status == MembershipStatus.Approved;

        if (g.ApprovalStatus != GroupApproval.Approved && !owner && !admin && !approvedMember) return NotFound();

        ViewBag.Uid = Uid;
        ViewBag.IsOwner = owner;
        ViewBag.IsAdmin = admin;
        ViewBag.IsMember = owner || approvedMember;
        ViewBag.MyStatus = owner ? "Approved" : (me?.Status.ToString() ?? "None");
        return View(g);
    }

    [HttpGet] public IActionResult Create() => View(new GroupForm());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(GroupForm f)
    {
        if (!ModelState.IsValid) return View(f);
        var isAdmin = User.IsInRole(Roles.Admin);
        var g = new StudyGroup { CreatorId = Uid, ApprovalStatus = isAdmin ? GroupApproval.Approved : GroupApproval.Pending };
        Apply(g, f);
        g.Members.Add(new GroupMember { UserId = Uid, Status = MembershipStatus.Approved });
        db.Groups.Add(g);
        await db.SaveChangesAsync();
        TempData["Success"] = isAdmin
            ? "Your group was created and is now public."
            : "Your group was submitted. It will appear publicly once an Admin approves it.";
        return RedirectToAction(nameof(My));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);
        ViewBag.Id = id;
        ViewBag.Live = g.ApprovalStatus == GroupApproval.Approved && !User.IsInRole(Roles.Admin);
        ViewBag.CurrentMembers = await ApprovedCount(id);
        return View(new GroupForm
        {
            Subject = g.Subject,
            Topic = g.Topic,
            SessionType = g.SessionType,
            Date = g.Date,
            Time = g.Time,
            Location = g.Location ?? "",
            Description = g.Description,
            MaxMembers = g.MaxMembers
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, GroupForm f)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);

        var current = await ApprovedCount(id);
        if (f.MaxMembers < current)
            ModelState.AddModelError(nameof(f.MaxMembers), $"This group already has {current} members, so the limit can't be lower than {current}.");

        if (!ModelState.IsValid)
        {
            ViewBag.Id = id;
            ViewBag.Live = g.ApprovalStatus == GroupApproval.Approved && !User.IsInRole(Roles.Admin);
            ViewBag.CurrentMembers = current;
            return View(f);
        }

        var wasApproved = g.ApprovalStatus == GroupApproval.Approved;
        var wasRejected = g.ApprovalStatus == GroupApproval.Rejected;
        var changed = HasChanges(g, f);
        Apply(g, f);

        var message = "Study group updated.";
        if (User.IsInRole(Roles.Admin))
        {
            g.ApprovalStatus = GroupApproval.Approved;
        }
        else if (wasRejected)
        {
            g.ApprovalStatus = GroupApproval.Pending;
            message = "Your group was updated and resubmitted for Admin approval.";
        }
        else if (wasApproved && changed)
        {
            g.ApprovalStatus = GroupApproval.Pending;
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

        var files = await db.Messages.Where(m => m.GroupId == id && m.AttachmentPath != null)
            .Select(m => m.AttachmentPath).ToListAsync();

        db.Groups.Remove(g);
        await db.SaveChangesAsync();
        media.Delete(files);

        TempData["Success"] = "Study group deleted.";
        return RedirectToAction(nameof(My));
    }

    
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestJoin(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null || g.ApprovalStatus != GroupApproval.Approved) return NotFound();
        if (g.CreatorId == Uid) return RedirectToAction(nameof(Details), new { id });

        var m = await db.Members.FirstOrDefaultAsync(x => x.GroupId == id && x.UserId == Uid);

        if (m?.Status != MembershipStatus.Approved && await ApprovedCount(id) >= g.MaxMembers)
        {
            TempData["Error"] = "This group is full. You can join if a member leaves.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (User.IsInRole(Roles.Admin))
        {
            if (m == null)
            {
                db.Members.Add(new GroupMember { GroupId = id, UserId = Uid, Status = MembershipStatus.Approved, JoinedAt = DateTime.UtcNow, LastReadMessageId = await LatestMessageId(id) });
                await db.SaveChangesAsync();
                TempData["Success"] = "You joined the group as an Admin.";
            }
            else if (m.Status != MembershipStatus.Approved)
            {
                m.Status = MembershipStatus.Approved;
                m.JoinedAt = DateTime.UtcNow;
                m.LastReadMessageId = await LatestMessageId(id);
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
        else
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

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, int requestId)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();
        if (g.CreatorId != Uid) return Denied(id);

        var r = await db.Members.Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == requestId && m.GroupId == id && m.Status == MembershipStatus.Pending);
        if (r == null) { TempData["Error"] = "That request no longer exists or was already handled."; return RedirectToAction(nameof(Details), new { id }); }

        if (await ApprovedCount(id) >= g.MaxMembers)
        {
            TempData["Error"] = "The group is full. Approve this request after a member leaves, or raise the member limit in Edit.";
            return RedirectToAction(nameof(Details), new { id });
        }

        r.Status = MembershipStatus.Approved;
        r.JoinedAt = DateTime.UtcNow;
        r.LastReadMessageId = await LatestMessageId(id);
        Notify.To(db, r.UserId, $"Your request to join {g.Subject} was approved. You can now use the group chat.", Url.Action(nameof(Details), "Groups", new { id }));
        await db.SaveChangesAsync();
        TempData["Success"] = $"{r.User.Name} was approved and can now use the group chat.";
        return RedirectToAction(nameof(Details), new { id });
    }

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
        Notify.To(db, r.UserId, $"Your request to join {g.Subject} was declined.", Url.Action(nameof(Details), "Groups", new { id }));
        await db.SaveChangesAsync();
        TempData["Success"] = $"{r.User.Name}'s request was declined.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Leave(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();

        var isMember = await db.Members.AnyAsync(x => x.GroupId == id && x.UserId == Uid && x.Status == MembershipStatus.Approved);
        if (!isMember && g.CreatorId != Uid) { TempData["Error"] = "You are not a member of this group."; return RedirectToAction(nameof(Details), new { id }); }

        var (error, newCreator) = await RemoveMember(g, Uid, true, "You left this group.");
        if (error != null) { TempData["Error"] = error; return RedirectToAction(nameof(Details), new { id }); }

        TempData["Success"] = newCreator == null ? "You left the group." : $"You left the group. {newCreator} is now the creator.";
        return RedirectToAction(nameof(My));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Kick(int id, int userId, string? returnTo)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();

        IActionResult Back() => returnTo == "chat"
            ? RedirectToAction(nameof(Chat), new { id })
            : RedirectToAction(nameof(Details), new { id });

        var isAdmin = User.IsInRole(Roles.Admin);
        if (!isAdmin && g.CreatorId != Uid) { TempData["Error"] = "Only the group creator or an Admin can remove members."; return Back(); }
        if (userId == Uid) { TempData["Error"] = "Use Leave group to leave."; return Back(); }

        var target = await db.Members.Include(m => m.User)
            .FirstOrDefaultAsync(m => m.GroupId == id && m.UserId == userId && m.Status == MembershipStatus.Approved);
        if (target == null) { TempData["Error"] = "That person is no longer a member of this group."; return Back(); }
        if (!isAdmin && target.User.Role == Roles.Admin) { TempData["Error"] = "Only an Admin can remove another Admin."; return Back(); }

        var name = target.User.Name;
        var (error, newCreator) = await RemoveMember(g, userId, false, "You were removed from this group.");
        if (error != null) { TempData["Error"] = error; return Back(); }

        TempData["Success"] = newCreator == null
            ? $"{name} was removed from the group."
            : $"{name} was removed from the group. {newCreator} is now the creator.";
        return Back();
    }

    async Task<(string? Error, string? NewCreator)> RemoveMember(StudyGroup g, int userId, bool self, string notice)
    {
        string? newCreator = null;

        if (g.CreatorId == userId)
        {
            var next = await db.Members.Include(m => m.User)
                .Where(m => m.GroupId == g.Id && m.Status == MembershipStatus.Approved && m.UserId != userId && !m.User.IsSuspended)
                .OrderBy(m => m.JoinedAt).ThenBy(m => m.Id)
                .FirstOrDefaultAsync();
            if (next == null)
                return (self
                    ? "You are the only active member, so you can't leave. Delete the group instead."
                    : "That person is the only active member, so they can't be removed. Delete the group instead.", null);

            g.CreatorId = next.UserId;
            newCreator = next.User.Name;
            Notify.To(db, next.UserId, $"You are now the creator of {g.Subject}. You can remove members and approve join requests.", Url.Action(nameof(Details), "Groups", new { id = g.Id }));
        }

        if (!self) Notify.To(db, userId, $"You were removed from {g.Subject}. You can send a new request to join.", Url.Action(nameof(Details), "Groups", new { id = g.Id }));

        var row = await db.Members.FirstOrDefaultAsync(m => m.GroupId == g.Id && m.UserId == userId && m.Status == MembershipStatus.Approved);
        if (row != null) db.Members.Remove(row);
        await db.SaveChangesAsync();

        try
        {
            await hub.Clients.User(userId.ToString()).SendAsync("RemovedFromGroup", g.Id, notice);
            foreach (var connection in ChatPresence.ConnectionsOf(g.Id, userId))
                await hub.Groups.RemoveFromGroupAsync(connection, $"g{g.Id}");
            await hub.Clients.Group($"g{g.Id}").SendAsync("MembersChanged");
        }
        catch { }

        return (null, newCreator);
    }

    async Task<List<ChatMemberDto>> ChatMembers(int gid, int creatorId)
    {
        var members = await db.Members
            .Where(m => m.GroupId == gid && m.Status == MembershipStatus.Approved)
            .OrderBy(m => m.JoinedAt)
            .Select(m => new ChatMemberDto(m.UserId, m.User.Name, m.UserId == creatorId, m.User.Role == Roles.Admin, m.User.AvatarPath))
            .ToListAsync();
        return members.OrderByDescending(m => m.IsCreator).ToList();
    }

    [HttpGet]
    public async Task<IActionResult> MembersPanel(int id)
    {
        var g = await db.Groups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.ApprovalStatus == GroupApproval.Approved);
        if (g == null || !await CanAccess(id)) return NotFound();

        var admin = User.IsInRole(Roles.Admin);
        return PartialView("_ChatMembers", new ChatVm
        {
            GroupId = id,
            MyId = Uid,
            MaxMembers = g.MaxMembers,
            CanModerate = g.CreatorId == Uid || admin,
            IsAdmin = admin,
            Members = await ChatMembers(id, g.CreatorId)
        });
    }

    public async Task<IActionResult> Chat(int id)
    {
        var g = await db.Groups.FindAsync(id);
        if (g == null) return NotFound();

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
            .Where(m => m.GroupId == id).OrderByDescending(m => m.Id).Take(ChatPageSize + 1).ToListAsync();
        var hasOlder = rows.Count > ChatPageSize;
        rows = rows.Take(ChatPageSize).ToList();
        rows.Reverse();
        var msgs = rows.Select(m => ToDto(m, m.User.Name)).ToList();

        var newest = rows.Count > 0 ? rows[^1].Id : 0;
        if (newest > 0)
        {
            var mine = await db.Members.FirstOrDefaultAsync(x => x.GroupId == id && x.UserId == Uid && x.Status == MembershipStatus.Approved);
            if (mine != null && (mine.LastReadMessageId ?? 0) < newest)
            {
                mine.LastReadMessageId = newest;
                await db.SaveChangesAsync();
            }
        }

        var members = await ChatMembers(id, g.CreatorId);

        var where = g.SessionType == SessionKind.Physical ? $"{g.SessionLabel} at {g.Location}" : g.SessionLabel;
        return View(new ChatVm
        {
            GroupId = id,
            Title = $"{g.Subject}: {g.Topic}",
            Subtitle = $"{where}, {g.When}",
            MyId = Uid,
            MaxMembers = g.MaxMembers,
            CanModerate = g.CreatorId == Uid || User.IsInRole(Roles.Admin),
            IsAdmin = User.IsInRole(Roles.Admin),
            HasOlder = hasOlder,
            Messages = msgs,
            Members = members
        });
    }

    [HttpGet]
    public async Task<IActionResult> Older(int id, int before)
    {
        var live = await db.Groups.AsNoTracking().AnyAsync(g => g.Id == id && g.ApprovalStatus == GroupApproval.Approved);
        if (!live || !await CanAccess(id)) return NotFound();

        var rows = await db.Messages.Include(m => m.User)
            .Where(m => m.GroupId == id && m.Id < before).OrderByDescending(m => m.Id).Take(OlderPageSize + 1).ToListAsync();
        var hasMore = rows.Count > OlderPageSize;
        rows = rows.Take(OlderPageSize).ToList();
        rows.Reverse();
        return Json(new { messages = rows.Select(m => ToDto(m, m.User.Name)).ToList(), hasMore });
    }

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
            media.Delete(new[] { saved.StoredName });
            throw;
        }

        var sender = await db.Users.Where(u => u.Id == Uid).Select(u => u.Name).FirstAsync();
        await hub.Clients.Group($"g{id}").SendAsync("ReceiveMessage", ToDto(msg, sender));
        return Ok(new { ok = true });
    }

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
        return PhysicalFile(path, m.AttachmentContentType ?? "application/octet-stream", enableRangeProcessing: true);
    }

    IActionResult Denied(int id) { TempData["Error"] = "Only the group creator can do that."; return RedirectToAction(nameof(Details), new { id }); }
}