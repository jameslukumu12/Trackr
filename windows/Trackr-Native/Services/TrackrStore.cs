using System.IO;
using System.Text.Json;
using Trackr.Native.Models;
namespace Trackr.Native.Services;

public sealed class TrackrStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public string DataDirectory { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Trackr");
    public string DataPath => Path.Combine(DataDirectory, "data.json");
    public TrackrData Data { get; private set; }
    public TrackrStore()
    {
        Directory.CreateDirectory(DataDirectory);
        try
        {
            if (File.Exists(DataPath)) Data = JsonSerializer.Deserialize<TrackrData>(File.ReadAllText(DataPath), Options) ?? Seed();
            else
            {
                var imported = Path.Combine(AppContext.BaseDirectory, "data.json");
                Data = File.Exists(imported) ? JsonSerializer.Deserialize<TrackrData>(File.ReadAllText(imported), Options) ?? Seed() : Seed();
            }
        }
        catch { Data = Seed(); }
        Data.Applications ??= []; Data.Contacts ??= []; Data.Documents ??= []; Data.Interviews ??= []; Data.EmailEvents ??= []; Data.Gmail ??= new();
        Save();
    }
    public void Save() => File.WriteAllText(DataPath, JsonSerializer.Serialize(Data, Options));
    private static TrackrData Seed() => new()
    {
        Applications = [
          new() { Company="Deloitte", Role="Technology Graduate Programme", Location="Dublin", Salary="€32k–€35k", Stage="Interview", DateApplied="2026-10-02", Deadline="2026-10-20", Notes="Prepare examples for teamwork and problem solving.", Source="Email Sync" },
          new() { Company="EY", Role="Technology Consulting Graduate", Location="Dublin", Stage="Assessment", DateApplied="2026-10-05", Deadline="16 Oct 2026", Notes="Online assessment pending.", Source="Email Sync" },
          new() { Company="KPMG", Role="Digital Transformation Graduate", Location="Dublin", Stage="Applied", DateApplied="2026-10-08" },
          new() { Company="Accenture", Role="Analyst Graduate Programme", Location="Dublin", Stage="Saved", Deadline="2026-10-25" }
        ],
        Contacts = [new() { Name="Aoife Murphy", Company="Deloitte", Title="Graduate Recruiter", Email="aoife@example.com", Notes="Met at university careers fair." }],
        Documents = [new() { Name="Technology CV", Type="CV", Version="v3", Updated="2026-10-10" }, new() { Name="Consulting Cover Letter", Type="Cover Letter", Version="v2", Updated="2026-10-09" }],
        Interviews = [new() { Company="Deloitte", Role="Technology Graduate Programme", Date="2026-10-18", Time="14:00", Format="Teams", Notes="Competency interview" }]
    };
}
