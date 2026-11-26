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
    Task<bool> IsMember(int groupId) => db.Members.AnyAsync(m => m.GroupId == groupId && m.UserId == Uid);

    public async Task JoinGroup(int groupId)
    {
        if (!await IsMember(groupId)) throw new HubException("You are not a member of this group.");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"g{groupId}");
    }

    public async Task SendMessage(int groupId, string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new HubException("Message cannot be empty.");
        if (text.Length > 1000) throw new HubException("Message is too long (max 1000 characters).");
        if (!await IsMember(groupId)) throw new HubException("You are not a member of this group.");

        var user = await db.Users.FindAsync(Uid) ?? throw new HubException("User not found.");
        var msg = new ChatMessage { GroupId = groupId, UserId = user.Id, Content = text, SentAt = DateTime.UtcNow };
        db.Messages.Add(msg);
        await db.SaveChangesAsync();
        await Clients.Group($"g{groupId}").SendAsync("ReceiveMessage", new MessageDto(user.Id, user.Name, msg.Content, msg.SentAt));
    }
}