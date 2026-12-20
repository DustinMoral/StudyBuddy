namespace StudyBuddy.Models;

public record AdminUserRow(int Id, string Name, string Username, string Email, string Role, int Created, int Joined, bool IsSuspended);

public class AdminDashboardVm
{
    public int CurrentUserId { get; set; }
    public int TotalUsers { get; set; }
    public int ApprovedGroups { get; set; }
    public int PendingGroups { get; set; }
    public List<StudyGroup> Pending { get; set; } = new();
    public List<StudyGroup> Groups { get; set; } = new();
    public List<AdminUserRow> Users { get; set; } = new();
}