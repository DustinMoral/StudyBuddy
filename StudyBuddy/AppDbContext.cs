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

        // "User" or "Admin". Rows that existed before this column was added become "User".
        b.Entity<User>().Property(u => u.Role).HasDefaultValue(Roles.User);

        // Stored as text ("Pending" / "Approved" / "Rejected"). Groups that existed before this
        // column was added become "Approved"; new groups are set to Pending by the controller.
        b.Entity<StudyGroup>().Property(g => g.ApprovalStatus)
            .HasConversion<string>().HasMaxLength(20).HasDefaultValue(GroupApproval.Approved);

        // One row per user per group; Status says whether that user is Pending, Approved or Rejected.
        b.Entity<GroupMember>().HasIndex(m => new { m.GroupId, m.UserId }).IsUnique();
        b.Entity<GroupMember>().Property(m => m.Status)
            .HasConversion<string>().HasMaxLength(20).HasDefaultValue(MembershipStatus.Approved);

        b.Entity<StudyGroup>().HasOne(g => g.Creator).WithMany().HasForeignKey(g => g.CreatorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<GroupMember>().HasOne(m => m.Group).WithMany(g => g.Members).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<GroupMember>().HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ChatMessage>().HasOne(m => m.Group).WithMany(g => g.Messages).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ChatMessage>().HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public static class Seeder
{
    // Seeds user accounts ONLY: no groups, members or messages. The platform starts empty.
    public static void Seed(AppDbContext db, IPasswordHasher<User> hasher)
    {
        User U(string name, string username, string email, string role = Roles.User)
        {
            var u = new User { Name = name, Username = username, Email = email, Role = role };
            u.PasswordHash = hasher.HashPassword(u, "Password123!");   // 12 characters
            return u;
        }

        if (!db.Users.Any())
        {
            db.Users.AddRange(
                U("Alice Santos", "Alice_Santos", "alice@studybuddy.test"),
                U("Bob Reyes", "Bob_Reyes", "bob@studybuddy.test"),
                U("Carol Lim", "Carol_Lim", "carol@studybuddy.test"));
            db.SaveChanges();
        }

        // Default administrator. Checked separately so it is also created on an existing database.
        if (!db.Users.Any(u => u.Role == Roles.Admin))
        {
            db.Users.Add(U("Administrator", "admin", "admin@studybuddy.test", Roles.Admin));
            db.SaveChanges();
        }
    }
}