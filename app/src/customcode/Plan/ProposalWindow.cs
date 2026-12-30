namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

public static class ProposalWindow
{
    static string L(string en, string cs) => Lang.L(en, cs);

    static bool Pending(ProposalEdit.Shape s) => s?.Proposal != null && s.Proposal.State == ProposalState.PROPOSED;

    public static string Md(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var b = new StringBuilder(s.Length + 8);
        foreach (var ch in s.Replace("\r", "").Replace("\n", " "))
        {
            if ("\\`*_[]<>#|~".IndexOf(ch) >= 0) b.Append('\\');
            b.Append(ch);
        }
        return b.ToString();
    }

    static T Read<T>(string payload, Func<JsonElement, T> read)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? read(doc.RootElement) : default;
        }
        catch (JsonException) { return default; }
    }

    static string D(DateTime? d) => d.HasValue ? Lang.Date(d.Value) : "";

    public static string Heading(ProposalEdit.Shape s) =>
        s?.Proposal == null ? "" : Pending(s) ? "What changes"
        : s.Proposal.State == ProposalState.ACCEPTED ? "What was changed" : "What it proposed (rejected)";

    public static string Headline(AppDatabase db, ProposalEdit.Shape s)
    {
        if (s?.Proposal == null || s.Kind == null) return "";
        var k = s.Kind; var pending = Pending(s);
        if (PlanUpdates.IsChange(k))
        {
            var what = PlanUpdates.TaskText(db, s.Case, s.Task, s.Milestone, s.Payload);
            return k == ProposalKind.DATE_CHANGE && s.Task == null && what != "–" && !IsTask(db, s) ? "Milestone " + what : "Task " + what;
        }
        if (k == ProposalKind.PROJECT) return pending ? "A new project will be created" : "A new project was created";
        if (k == ProposalKind.REOPEN) return pending ? "The project will be opened again" : "The project was opened again";
        if (k == ProposalKind.TASK) return "New task";
        if (k == ProposalKind.MILESTONE) return Read(s.Payload, e => Proposals.Str(e, "kind")).ToUpperInvariant() == "GATE" ? "New gate" : "New milestone";
        if (k == ProposalKind.RISK) return "New risk of the project";
        if (k == ProposalKind.DECISION) return pending ? "A decision will be recorded in the project's history"
            : "A decision recorded in the project's history";
        return pending ? "A note will be recorded in the project's history"
            : "A note recorded in the project's history";
    }

    static bool IsTask(AppDatabase db, ProposalEdit.Shape s) => Read(s.Payload, e => Proposals.TaskOf(db, s.Case, s.Task, e)) != null;

    public static string Lines(AppDatabase db, ProposalEdit.Shape s)
    {
        if (s?.Proposal == null || s.Kind == null) return "";
        var k = s.Kind; var p = s.Proposal; var pending = Pending(s);
        var lines = new List<string>();
        void Add(string label, string value) { if (!string.IsNullOrWhiteSpace(value) && value != "–") lines.Add(label + ": " + Md(value.Trim())); }
        if (PlanUpdates.IsChange(k))
        {
            foreach (var c in PlanUpdates.Changes(db, k, s.Case, s.Task, s.Milestone, s.Payload))
                lines.Add(Md(c.What) + ": " + (pending ? Md(c.Was) + " → " : "") + "**" + Md(c.Will) + "**");
            if (lines.Count == 0) lines.Add("The proposal names no change.");
            return string.Join("  \n", lines);
        }
        var e0 = s.Payload;
        if (k == ProposalKind.PROJECT || k == ProposalKind.REOPEN)
        {
            foreach (var (label, value) in MeetingProposals.Lines(s))
                if (label == "") lines.Add("**" + Md(value) + "**"); else Add(label, value);
            if (k == ProposalKind.PROJECT && s.Proposal.State == ProposalState.ACCEPTED && s.Case != null) Add("Project", WorkItemInbox.ProjectLabel(s.Case));
            return string.Join("  \n", lines);
        }
        if (k == ProposalKind.TASK)
        {
            lines.Add("**" + Md(Read(e0, e => Proposals.Any(e, "name", "title")) is string n && n != "" ? n : p.Title) + "**");
            Add("Assignee", Read(e0, e => Proposals.Any(e, "owner", "assignee", "responsible", "person")));
            var start = Read(e0, e => Proposals.AnyDate(e, "start", "startDate")); var due = Read(e0, e => Proposals.AnyDate(e, "due", "dueDate", "end", "date"));
            Add("From – to", start.HasValue || due.HasValue ? (D(start) == "" ? "…" : D(start)) + " – " + (D(due) == "" ? "…" : D(due)) : "");
            var hours = Read(e0, e => Proposals.AnyNum(e, "hours", "estimateHours", "estimatedHours", "estimate"));
            Add("Estimate", hours > 0m ? hours.ToString("0.##") + " h" : "");
            var ms = Read(e0, e => Proposals.Str(e, "milestone"));
            Add("Milestone or gate", ms != "" && Proposals.MilestoneOf(db, s.Case, ms) is Milestone m ? ((m.Code ?? "") + " " + (m.Name ?? "")).Trim() : ms);
            Add("Depends on", Read(e0, e => string.Join(", ", Proposals.Strs(e, "dependsOn"))));
        }
        else if (k == ProposalKind.MILESTONE)
        {
            lines.Add("**" + Md(Read(e0, e => Proposals.Str(e, "name")) is string n && n != "" ? n : p.Title) + "**");
            Add("Due date", D(Read(e0, e => Proposals.Date(e, "due"))));
            Add("Criteria", Read(e0, e => Proposals.Str(e, "criteria")));
        }
        else if (k == ProposalKind.RISK)
        {
            lines.Add("**" + Md(Read(e0, e => Proposals.Str(e, "title")) is string n && n != "" ? n : p.Title) + "**");
            var level = (Read(e0, e => Proposals.Str(e, "level")) ?? "").ToUpperInvariant();
            Add("Level", (level == "CRITICAL" ? RiskLevel.CRITICAL : level == "HIGH" ? RiskLevel.HIGH : level == "LOW" ? RiskLevel.LOW : RiskLevel.MEDIUM).Name);
            Add("Mitigation", Read(e0, e => Proposals.Str(e, "mitigation")));
        }
        else lines.Add("**" + Md(p.Title) + "**");
        if (!PlanUpdates.IsChange(k)) Add("Project", s.Case?.Name ?? "none (choose it below)");
        return string.Join("  \n", lines);
    }

    public static string EditedNote(ProposalEdit.Shape s) =>
        s != null && s.Edited ? "Corrected in this window: Accept saves the corrections and performs them." : "";

    public static string Source(Proposal p)
    {
        if (p == null) return "";
        var lines = new List<string>();
        if (p.Meeting != null)
            lines.Add("From the meeting " + "**" + Md(p.Meeting.Name) + "**" + (p.Meeting.Date == default ? "" : ", " + Lang.Stamp(p.Meeting.Date)));
        else if (p.PlanUpdate != null)
            lines.Add("From the table " + "**" + Md(PlanUpdates.FileText(p.PlanUpdate)) + "**" + ", uploaded " + Lang.Stamp(p.PlanUpdate.CreatedDate)
                + (p.PlanUpdate.RequestedBy == null ? "" : " by " + Md(p.PlanUpdate.RequestedBy.Name)));
        else
            lines.Add(Md(WorkItems.SourceLabel(p.Source)) + ", " + Lang.Stamp(p.CreatedDate));
        var quote = ProjectsUi.ProposalQuote(p);
        if (quote != "") lines.Add("> " + Md(quote));
        return string.Join("\n\n", lines);
    }

    public static string Impact(AppDatabase db, ProposalEdit.Shape s)
    {
        if (s?.Proposal == null) return "";
        var text = s.Edited && s.Kind == ProposalKind.DATE_CHANGE ? Proposals.ImpactText(db, s.Case, s.Task, s.Payload) : s.Edited ? "" : s.Proposal.Impact ?? "";
        return string.IsNullOrWhiteSpace(text) ? "" : "Impact: " + text.Trim();
    }

    public static string Plain(string md)
    {
        if (string.IsNullOrEmpty(md)) return "";
        var s = md.Replace("  \n", "\n").Replace("**", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\\(.)", "$1");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?m)^>\s?", "");
        return s.Trim();
    }

    public static string LineAt(string md, int i)
    {
        var lines = Plain(md).Split('\n').Select(x => x.Trim()).Where(x => x != "").ToList();
        return i < lines.Count ? lines[i] : "";
    }

    public static string SourceLine(Proposal p)
    {
        if (p == null) return "";
        if (p.Meeting != null)
            return "From the meeting " + p.Meeting.Name + (p.Meeting.Date == default ? "" : ", " + Lang.Stamp(p.Meeting.Date));
        if (p.PlanUpdate != null)
            return "From the table " + PlanUpdates.FileText(p.PlanUpdate) + ", uploaded " + Lang.Stamp(p.PlanUpdate.CreatedDate)
                + (p.PlanUpdate.RequestedBy == null ? "" : " by " + p.PlanUpdate.RequestedBy.Name);
        return WorkItems.SourceLabel(p.Source) + ", " + Lang.Stamp(p.CreatedDate);
    }

    public static string QuoteLine(Proposal p) => ProjectsUi.ProposalQuote(p);

    public static string Detail(Proposal p) => p == null ? "" : (p.Detail ?? "").Trim();

    public static string Subtitle(ProposalEdit.Shape s)
    {
        if (s?.Proposal == null) return "";
        var parts = new List<string> { s.Kind?.Name ?? "", s.Case?.Name ?? "" };
        if (!Pending(s)) parts.Add(s.Proposal.State?.Name ?? "");
        return string.Join(" · ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    public static bool CanDecide(AppDatabase db, IBusinessContext ctx, Proposal p) =>
        p != null && p.State == ProposalState.PROPOSED && CanDecideOf(db, ctx, p.Kind, p.Case) && Scope.CanView(db, ctx, p);

    public static bool CanDecideOf(AppDatabase db, IBusinessContext ctx, ProposalKind kind, Case c) =>
        kind == ProposalKind.PROJECT ? MeetingProposals.CanCreateProjects(db, ctx) : CanDecideIn(db, ctx, c);

    public static bool CanDecideIn(AppDatabase db, IBusinessContext ctx, Case c) =>
        Access.Can(ctx, db, Permission.PlanWrite) && (c == null ? Access.IsManager(db, ctx) : Access.LeadsProject(db, ctx, c));

    public static string From(Proposal p)
    {
        if (p == null) return "";
        var what = p.Meeting != null ? p.Meeting.Name ?? "" : p.PlanUpdate != null ? "Table " + PlanUpdates.FileText(p.PlanUpdate) : WorkItems.SourceLabel(p.Source);

        var day = p.Meeting != null && p.Meeting.Date != default ? p.Meeting.Date : p.CreatedDate;
        return (string.IsNullOrWhiteSpace(what) ? "" : what.Trim() + " · ") + Lang.Day(day);
    }

    public static string Url(AppDatabase db, Proposal p, string from = "")
    {
        if (p == null) return "";

        if (p.State != ProposalState.PROPOSED) return App.Urls.Pages.Proposal_detail.GenerateModal(p);
        var m = ProposalEdit.ModelOf(db, p);
        m.From = from ?? "";
        return Invariant(App.Urls.Pages.ReviewProposal.GenerateModal(m), m);
    }

    static string Invariant(string url, ReviewProposalModel m)
    {
        var q = url.IndexOf('?');
        if (q < 0) return url;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var keep = url.Substring(q + 1).Split('&').Where(x => x != "" && !x.StartsWith("Due=") && !x.StartsWith("Start=") && !x.StartsWith("Hours=")).ToList();
        if (m.Due.HasValue) keep.Add("Due=" + m.Due.Value.ToString("yyyy-MM-dd", inv));
        if (m.Start.HasValue) keep.Add("Start=" + m.Start.Value.ToString("yyyy-MM-dd", inv));
        if (m.Hours.HasValue) keep.Add("Hours=" + m.Hours.Value.ToString("0.##", inv));
        return url.Substring(0, q + 1) + string.Join("&", keep);
    }

    public static string Link(AppDatabase db, Proposal p) => p == null ? "" : "[" + Md(p.Title) + "](" + Url(db, p) + ")";

    public static string Link(AppDatabase db, IBusinessContext ctx, Proposal p, string from = "") =>
        p == null ? "" : "[" + Md(p.Title) + "](" + UrlFor(db, ctx, p, from) + ")";

    public static string UrlFor(AppDatabase db, IBusinessContext ctx, Proposal p, string from = "") =>
        p == null ? "" : CanDecide(db, ctx, p) || p.State != ProposalState.PROPOSED ? Url(db, p, from) : App.Urls.Pages.Proposal_detail.GenerateModal(p);

    public static string Back(Proposal p, string from)
    {
        try
        {
            if (from == "meeting" && p?.Meeting != null) return App.Urls.Pages.Meeting_detail.Generate(p.Meeting);
            if (from == "project" && p?.Case != null) return App.Urls.Pages.Case_detail.Generate(p.Case);
            if (from == "table" && p?.PlanUpdate != null) return App.Urls.Pages.PlanUpdate_detail.Generate(p.PlanUpdate);
        }
        catch (Exception) { }
        return App.Urls.Pages.Inbox.Generate();
    }

    public static bool Old(Proposal p) => p != null && (DateTime.Today - p.CreatedDate.Date).TotalDays > 7;
}
