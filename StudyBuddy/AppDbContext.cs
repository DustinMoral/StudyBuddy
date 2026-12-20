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
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(u => u.Email).IsUnique();

        
        
        
        b.Entity<User>().Property(u => u.Username).UseCollation("NOCASE");
        b.Entity<User>().HasIndex(u => u.Username).IsUnique();

        
        b.Entity<User>().Property(u => u.Role).HasDefaultValue(Roles.User);

        
        
        b.Entity<StudyGroup>().Property(g => g.ApprovalStatus)
            .HasConversion<string>().HasMaxLength(20).HasDefaultValue(GroupApproval.Approved);

       
        b.Entity<GroupMember>().HasIndex(m => new { m.GroupId, m.UserId }).IsUnique();
        b.Entity<GroupMember>().Property(m => m.Status)
            .HasConversion<string>().HasMaxLength(20).HasDefaultValue(MembershipStatus.Approved);

        b.Entity<Notification>().HasIndex(n => new { n.UserId, n.IsRead });
        b.Entity<Notification>().HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);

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
        User U(string name, string username, string email, string role = Roles.User)
        {
            var u = new User { Name = name, Username = username, Email = email, Role = role };
            u.PasswordHash = hasher.HashPassword(u, "Password123!");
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

        
        if (!db.Users.Any(u => u.Role == Roles.Admin))
        {
            db.Users.Add(U("Administrator", "admin", "admin@studybuddy.test", Roles.Admin));
            db.SaveChanges();
        }
    }
}