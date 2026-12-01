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
    async Task<bool> CanChat(int groupId)
    {
        var g = await db.Groups.Where(x => x.Id == groupId)
            .Select(x => new { x.CreatorId, x.ApprovalStatus }).FirstOrDefaultAsync();
        if (g == null || g.ApprovalStatus != GroupApproval.Approved) return false;
        return g.CreatorId == Uid
            || await db.Members.AnyAsync(m => m.GroupId == groupId && m.UserId == Uid && m.Status == MembershipStatus.Approved);
    }

    public async Task JoinGroup(int groupId)
    {
        if (!await CanChat(groupId)) throw new HubException("You are not an approved member of this group.");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"g{groupId}");
    }

    public async Task SendMessage(int groupId, string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new HubException("Message cannot be empty.");
        if (text.Length > 1000) throw new HubException("Message is too long (max 1000 characters).");
        if (!await CanChat(groupId)) throw new HubException("You are not an approved member of this group.");

        var user = await db.Users.FindAsync(Uid) ?? throw new HubException("User not found.");
        var msg = new ChatMessage { GroupId = groupId, UserId = user.Id, Content = text, SentAt = DateTime.UtcNow };
        db.Messages.Add(msg);
        await db.SaveChangesAsync();
        await Clients.Group($"g{groupId}").SendAsync("ReceiveMessage", new MessageDto(user.Id, user.Name, msg.Content, msg.SentAt));
    }
}