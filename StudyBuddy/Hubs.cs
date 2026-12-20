using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Data;
using StudyBuddy.Models;
using StudyBuddy.Services;
namespace StudyBuddy.Hubs;

public static class ChatPresence
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Connection, int Group), int> map = new();

    public static void Add(string connectionId, int groupId, int userId) => map[(connectionId, groupId)] = userId;

    public static void RemoveConnection(string connectionId)
    {
        foreach (var key in map.Keys.Where(k => k.Connection == connectionId).ToList())
            map.TryRemove(key, out _);
    }

    public static List<string> ConnectionsOf(int groupId, int userId) =>
        map.Where(kv => kv.Key.Group == groupId && kv.Value == userId).Select(kv => kv.Key.Connection).ToList();
}

[Authorize]
public class ChatHub(AppDbContext db, ChatMediaStore media) : Hub
{
    int Uid => int.Parse(Context.UserIdentifier!);

    
    async Task EnsureCanChat(int groupId)
    {
        if (await db.Users.AnyAsync(u => u.Id == Uid && u.IsSuspended))
            throw new HubException("Your account is suspended.");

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
        ChatPresence.Add(Context.ConnectionId, groupId, Uid);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        ChatPresence.RemoveConnection(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task DeleteMessage(int groupId, int messageId)
    {
        await EnsureCanChat(groupId);

        var msg = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId && m.GroupId == groupId);
        if (msg == null) throw new HubException("That message no longer exists.");

        var isCreator = await db.Groups.AnyAsync(g => g.Id == groupId && g.CreatorId == Uid);
        var isAdmin = await db.Users.AnyAsync(u => u.Id == Uid && u.Role == Roles.Admin);
        if (msg.UserId != Uid && !isCreator && !isAdmin)
            throw new HubException("You can only delete your own messages.");

        var file = msg.AttachmentPath;
        db.Messages.Remove(msg);
        await db.SaveChangesAsync();
        media.Delete(new[] { file });

        await Clients.Group($"g{groupId}").SendAsync("MessageDeleted", messageId);
    }

    public async Task MarkRead(int groupId, int messageId)
    {
        var member = await db.Members.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == Uid && x.Status == MembershipStatus.Approved);
        if (member == null || (member.LastReadMessageId ?? 0) >= messageId) return;
        member.LastReadMessageId = messageId;
        await db.SaveChangesAsync();
    }

    public async Task Typing(int groupId)
    {
        await EnsureCanChat(groupId);
        var name = await db.Users.Where(u => u.Id == Uid).Select(u => u.Name).FirstOrDefaultAsync();
        if (name == null) return;
        await Clients.OthersInGroup($"g{groupId}").SendAsync("Typing", Uid, name);
    }

    public async Task EditMessage(int groupId, int messageId, string text)
    {
        text = (text ?? "").Trim();
        if (text.Length > 1000) throw new HubException("Message is too long (max 1000 characters).");
        await EnsureCanChat(groupId);

        var msg = await db.Messages.FirstOrDefaultAsync(m => m.Id == messageId && m.GroupId == groupId);
        if (msg == null) throw new HubException("That message no longer exists.");
        if (msg.UserId != Uid) throw new HubException("You can only edit your own messages.");
        if (text.Length == 0 && msg.AttachmentPath == null) throw new HubException("Message cannot be empty.");
        if (msg.Content == text) return;

        msg.Content = text;
        msg.EditedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await Clients.Group($"g{groupId}").SendAsync("MessageEdited", messageId, msg.Content, msg.EditedAt);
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
        await Clients.Group($"g{groupId}").SendAsync("ReceiveMessage", new MessageDto(user.Id, user.Name, msg.Content, msg.SentAt, msg.Id));
    }
}