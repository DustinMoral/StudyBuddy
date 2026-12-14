using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Models;
namespace StudyBuddy.Hubs;

[Authorize]
public class ChatHub(AppDbContext db) : Hub
{
    int Uid => int.Parse(Context.UserIdentifier!);

    // Chat requires: the group is Admin-approved AND the user is its creator or an approved member.
    // Checked on every call, so a group sent back for re-approval stops accepting messages immediately.
    async Task EnsureCanChat(int groupId)
    {
        var g = await db.Groups.Where(x => x.Id == groupId)
            .Select(x => new { x.CreatorId, x.ApprovalStatus }).FirstOrDefaultAsync();
        if (g == null) throw new HubException("This group no longer exists.");
        if (g.ApprovalStatus != GroupApproval.Approved) throw new HubException("Chat is paused until an Admin approves this group.");

        var allowed = g.CreatorId == Uid
            || await db.Members.AnyAsync(m => m.GroupId == groupId && m.UserId == Uid && m.Status == MembershipStatus.Approved);
        if (!allowed) throw new HubException("You are not an approved member of this group.");
    }

    public async Task JoinGroup(int groupId)
    {
        await EnsureCanChat(groupId);
        await Groups.AddToGroupAsync(Context.ConnectionId, $"g{groupId}");
    }

    public async Task SendMessage(int groupId, string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new HubException("Message cannot be empty.");
        if (text.Length > 1000) throw new HubException("Message is too long (max 1000 characters).");
        await EnsureCanChat(groupId);

        var user = await db.Users.FindAsync(Uid) ?? throw new HubException("User not found.");
        var msg = new ChatMessage { GroupId = groupId, UserId = user.Id, Content = text, SentAt = DateTime.UtcNow };
        db.Messages.Add(msg);
        await db.SaveChangesAsync();
        await Clients.Group($"g{groupId}").SendAsync("ReceiveMessage", new MessageDto(user.Id, user.Name, msg.Content, msg.SentAt));
    }
}