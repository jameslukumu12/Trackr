using System.Text.Json.Serialization;
namespace Trackr.Native.Models;

public sealed class TrackrData
{
    public Profile Profile { get; set; } = new();
    public List<ApplicationItem> Applications { get; set; } = [];
    public List<ContactItem> Contacts { get; set; } = [];
    public List<DocumentItem> Documents { get; set; } = [];
    public List<InterviewItem> Interviews { get; set; } = [];
    public List<EmailEvent> EmailEvents { get; set; } = [];
    public GmailState Gmail { get; set; } = new();
}
public sealed class Profile { public string Name { get; set; } = "James"; public string Email { get; set; } = ""; public int Goal { get; set; } = 25; }
public sealed class ApplicationItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString(); public string Company { get; set; } = ""; public string Role { get; set; } = "";
    public string Location { get; set; } = ""; public string Salary { get; set; } = ""; public string Stage { get; set; } = "Saved";
    public string DateApplied { get; set; } = ""; public string Deadline { get; set; } = ""; public string Link { get; set; } = "";
    public string Notes { get; set; } = ""; public string Source { get; set; } = "Manual"; public string UpdatedAt { get; set; } = DateTime.Now.ToString("s");
}
public sealed class ContactItem { public string Id { get; set; } = Guid.NewGuid().ToString(); public string Name { get; set; } = ""; public string Company { get; set; } = ""; public string Title { get; set; } = ""; public string Email { get; set; } = ""; public string Notes { get; set; } = ""; }
public sealed class DocumentItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Version { get; set; } = "";
    public string Updated { get; set; } = "";
    // Relative to %LOCALAPPDATA%\Trackr\Documents. Kept optional for old data.json files.
    public string FilePath { get; set; } = "";
    public long FileSize { get; set; }
    [JsonIgnore] public string FileName => string.IsNullOrWhiteSpace(FilePath) ? "Not uploaded" : System.IO.Path.GetFileName(FilePath);
}
public sealed class InterviewItem { public string Id { get; set; } = Guid.NewGuid().ToString(); public string Company { get; set; } = ""; public string Role { get; set; } = ""; public string Date { get; set; } = ""; public string Time { get; set; } = ""; public string Format { get; set; } = ""; public string Notes { get; set; } = ""; public string LastReminderKey { get; set; } = ""; }
public sealed class GmailState { public bool Connected { get; set; } public string Email { get; set; } = ""; public string? LastSync { get; set; } }
public sealed class EmailEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString(); public string GmailMessageId { get; set; } = "";
    public string Subject { get; set; } = ""; public string From { get; set; } = ""; public string To { get; set; } = ""; public string Cc { get; set; } = ""; public string Body { get; set; } = ""; public string Snippet { get; set; } = "";
    public string ReceivedAt { get; set; } = ""; public string Company { get; set; } = ""; public string SuggestedStage { get; set; } = "";
    public double Confidence { get; set; } public string Reason { get; set; } = ""; public string Status { get; set; } = "review";
    public string? ApplicationId { get; set; }
}
