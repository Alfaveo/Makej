namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MeetingFlow
{
    static bool Cs => false;
    internal static string L(string en, string cs) => en;

    public static string DefaultName(DateTime? date) =>
        "Weekly meeting week " + PlanCalendar.IsoWeek((date ?? DateTime.Today).Date);

    public static List<Employee> TeamOf(Case c)
    {
        var list = new List<Employee>();
        if (c == null) return list;
        if (c.Owner != null) list.Add(c.Owner);
        if (c.Deputy != null) list.Add(c.Deputy);
        foreach (var e in c.Team ?? new List<Employee>()) list.Add(e);
        return list.Where(e => e != null && e.Status == EmployeeStatus.ACTIVE).GroupBy(e => e.Id).Select(g => g.First()).ToList();
    }

    public static List<Employee> TeamFor(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var team = TeamOf(c);
        if (team.Count == 0) return team;
        var ids = team.Select(e => e.Id).ToList();
        var seen = Scope.ActiveEmployees(db, ctx, db.EmployeeSet).Where(e => ids.Contains(e.Id)).Select(e => e.Id).ToList();
        return team.Where(e => seen.Contains(e.Id)).ToList();
    }

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && MeetingsOverview.CanCreate(db, ctx) && Scope.CanView(db, ctx, c) && TenantModules.On(db, c, TenantModule.Meetings);

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, IEnumerable<Case> projects)
    {
        var list = (projects ?? Enumerable.Empty<Case>()).Where(c => c != null).ToList();

        if (list.Count == 0) return MeetingsOverview.CanCreate(db, ctx) && TenantModules.OnCurrent(db, ctx, TenantModule.Meetings);
        return MeetingsOverview.CanCreate(db, ctx) && list.All(c => CanCreate(db, ctx, c) && Scope.InCurrentTenant(db, ctx, c));
    }

    public static List<Case> ProjectsOf(IEnumerable<Case> chosen, Case from)
    {
        var list = (chosen ?? Enumerable.Empty<Case>()).Where(c => c != null).GroupBy(c => c.Id).Select(g => g.First()).ToList();
        if (list.Count == 0 && from != null) list.Add(from);
        return list;
    }

    public static List<Employee> TeamOf(IEnumerable<Case> projects) =>
        (projects ?? Enumerable.Empty<Case>()).SelectMany(c => TeamOf(c)).GroupBy(e => e.Id).Select(g => g.First()).ToList();

    public static (Meeting Meeting, string Text) Create(AppDatabase db, IBusinessContext ctx, IEnumerable<Case> projects, string name, DateTime? date,
        IEnumerable<Employee> participants, string transcript, IDocument audio = null)
    {
        var list = (projects ?? Enumerable.Empty<Case>()).Where(c => c != null).GroupBy(c => c.Id).Select(g => g.First()).ToList();
        if (!CanCreate(db, ctx, list)) throw new BusinessException("You cannot add a meeting to this project.");
        var m = db.MeetingSet.Add(new Meeting
        {
            Name = string.IsNullOrWhiteSpace(name) ? DefaultName(date) : name.Trim(),
            Date = date ?? DateTime.Now,
            Tenant = list.FirstOrDefault()?.Tenant ?? TenantContext.Current(db, ctx),
            Transcript = transcript ?? "",
            Summary = "",
            Feedback = "",
        });
        foreach (var c in list) MeetingCases.Add(m, c);

        var people = (participants ?? Enumerable.Empty<Employee>()).Where(e => e != null).ToList();
        if (people.Count == 0) people = TeamOf(list);
        foreach (var e in people.GroupBy(e => e.Id).Select(g => g.First()))
            m.Participants.Add(e);

        if (audio != null && audio.HasAnyRevision())
        {
            db.SaveChanges();
            var rev = audio.GetLatestRevision();
            m.Audio.AddRevision(rev.FileName, rev.Content);
        }
        db.SaveChanges();
        // In the standalone edition, processing a recording or notes requires an explicit action.
        return (m, "Meeting saved.");
    }

    public static string LiveState(Meeting m)
    {
        if (m == null) return "";
        if (MeetingJobs.Busy(m))
            return MeetingJobs.StateText(m) + " " + "It takes about a minute.";
        var text = MeetingJobs.StateText(m);
        if (m.AiJobState != MeetingJobs.Done) return text;
        string url;
        try { url = App.Urls.Pages.Meeting_detail.Generate(m); } catch { url = ""; }
        var next = m.AiJob == MeetingJobs.Transcribe
            ? "Open the transcript and process it with AI"
            : "Show the summary and the proposals";
        return "**" + text + "**" + (url == "" ? "" : "\n\n[" + next + "](" + url + ")");
    }

    public static string LiveResult(Meeting m)
    {
        if (m == null || m.AiJobState != MeetingJobs.Done) return "";
        if (m.AiJob == MeetingJobs.Transcribe)
        {
            var lines = (m.Transcript ?? "").Replace("\r", "").Split('\n').Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            return string.Join("  \n", lines.Take(12)) + (lines.Count > 12 ? "  \n…" : "");
        }
        return m.Summary ?? "";
    }

    public static string BusyText(Meeting m) =>
        MeetingJobs.StateText(m) + " " + "It takes about a minute; the summary and the proposals appear below by themselves.";
}
