using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StudyBuddy.Models;
namespace StudyBuddy.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<StudyGroup> Groups => Set<StudyGroup>();
    public DbSet<GroupMember> Members => Set<GroupMember>();
    public DbSet<ChatMessage> Messages => Set<ChatMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(u => u.Email).IsUnique();

        // Usernames keep the case the user typed ("Maria_S"), but "maria_s" counts as the same name.
        // SQLite's NOCASE collation makes comparisons and the unique index case-insensitive.
        // (If you switch to SQL Server, remove this line: its default collation is already case-insensitive.)
        b.Entity<User>().Property(u => u.Username).UseCollation("NOCASE");
        b.Entity<User>().HasIndex(u => u.Username).IsUnique();

        b.Entity<GroupMember>().HasIndex(m => new { m.GroupId, m.UserId }).IsUnique();
        b.Entity<StudyGroup>().HasOne(g => g.Creator).WithMany().HasForeignKey(g => g.CreatorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<GroupMember>().HasOne(m => m.Group).WithMany(g => g.Members).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<GroupMember>().HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ChatMessage>().HasOne(m => m.Group).WithMany(g => g.Messages).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ChatMessage>().HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public static class Seeder
{
    public static void Seed(AppDbContext db, IPasswordHasher<User> hasher)
    {
        if (db.Users.Any()) return;
        User U(string name, string username, string email)
        {
            var u = new User { Name = name, Username = username, Email = email };
            u.PasswordHash = hasher.HashPassword(u, "Password123!");   // 12 characters
            return u;
        }
        var alice = U("Alice Santos", "Alice_Santos", "alice@studybuddy.test");   // 12 chars
        var bob = U("Bob Reyes", "Bob_Reyes", "bob@studybuddy.test");             // 9 chars
        var carol = U("Carol Lim", "Carol_Lim", "carol@studybuddy.test");         // 9 chars
        db.Users.AddRange(alice, bob, carol);
        db.SaveChanges();

        StudyGroup G(User c, string s, string t, SessionKind kind, int daysFromToday, int hour, string? location, string d)
        {
            var g = new StudyGroup
            {
                Subject = s,
                Topic = t,
                SessionType = kind,
                Date = DateOnly.FromDateTime(DateTime.Today.AddDays(daysFromToday)),
                Time = new TimeOnly(hour, 0),
                Location = kind == SessionKind.Physical ? location : null,
                Description = d,
                CreatorId = c.Id
            };
            g.Members.Add(new GroupMember { UserId = c.Id });
            return g;
        }

        var calc = G(alice, "Mathematics", "Calculus II: Integration", SessionKind.Online, 2, 19, null,
            "Problem-solving session on integration techniques and series.");
        var algo = G(bob, "Computer Science", "Data Structures & Algorithms", SessionKind.Online, 3, 20, null,
            "Practice LeetCode-style problems and review Big-O together.");
        var chem = G(carol, "Chemistry", "Organic Chemistry Basics", SessionKind.Physical, 5, 10, "Main Library, Room 204",
            "In-person review of reaction mechanisms, nomenclature and exam prep.");
        calc.Members.Add(new GroupMember { UserId = bob.Id });
        algo.Members.Add(new GroupMember { UserId = alice.Id });
        db.Groups.AddRange(calc, algo, chem);
        db.SaveChanges();

        var now = DateTime.UtcNow;
        db.Messages.AddRange(
            new ChatMessage { GroupId = calc.Id, UserId = alice.Id, Content = "Welcome everyone! First topic: integration by parts.", SentAt = now.AddHours(-3) },
            new ChatMessage { GroupId = calc.Id, UserId = bob.Id, Content = "Thanks Alice, I'll bring practice problems.", SentAt = now.AddHours(-2) },
            new ChatMessage { GroupId = algo.Id, UserId = bob.Id, Content = "Let's start with binary search and two pointers.", SentAt = now.AddHours(-1) });
        db.SaveChanges();
    }
}