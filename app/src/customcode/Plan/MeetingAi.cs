namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static class MeetingAi
{

    public const int MaxOpen = 40, MaxClosed = 20, MaxDetailed = 4;

    static readonly CaseStatus[] OpenStates = { CaseStatus.NEW, CaseStatus.OPEN, CaseStatus.SENT, CaseStatus.TESTING, CaseStatus.APPROVED_x, CaseStatus.REVIEW_x, CaseStatus.ACCEPTED_x };

    public static bool IsOpen(Case c) => c?.Status != null && OpenStates.Contains(c.Status);

    public static bool IsClosed(Case c) => c?.Status == CaseStatus.RESOLVED;

    public static List<Case> SeenBy(AppDatabase db, Tenant tenant, Employee e)
    {
        if (e == null) return new List<Case>();
        var tid = tenant?.Id;
        var all = db.CaseSet.Where(c => c.Tenant.Id == tid).ToList();
        var user = e.Account;
        if (user != null && tid != null)
        {
            var role = db.TenantMembershipSet.Where(m => m.Tenant.Id == tid && m.Active && m.User == user).Select(m => m.Role).FirstOrDefault();
            if (role == TenantRole.OWNER || role == TenantRole.ADMIN || role == TenantRole.READONLY) return all;
        }
        var id = e.Id;
        return all.Where(c => c.Owner?.Id == id || c.Deputy?.Id == id || (c.Team ?? new List<Employee>()).Any(t => t.Id == id)
            || c.Product?.Owner?.Id == id || c.Product?.BackupOwner?.Id == id || (c.Product?.Team ?? new List<Employee>()).Any(t => t.Id == id)).ToList();
    }

    public sealed class Candidates
    {
        public List<Case> Meeting = new();
        public List<Case> Open = new();
        public List<Case> Closed = new();
        public List<Case> Detailed = new();
        public IEnumerable<Case> All => Meeting.Concat(Open).Concat(Closed);
    }

    public static Candidates For(AppDatabase db, Meeting m)
    {
        var x = new Candidates { Meeting = MeetingCases.Of(m) };
        var tenant = MeetingCases.TenantOf(m);
        var seen = SeenBy(db, tenant, m.AiJobBy);
        var mine = x.Meeting.Select(c => c.Id).ToList();
        var text = (m.Transcript ?? "").ToLowerInvariant();
        int Hits(Case c) => Named(text, c) ? 1 : 0;
        var since = DateTime.Today.AddMonths(-12);
        x.Open = seen.Where(c => !mine.Contains(c.Id) && IsOpen(c)).OrderByDescending(Hits).ThenBy(c => c.Name).Take(MaxOpen).ToList();
        x.Closed = seen.Where(c => !mine.Contains(c.Id) && IsClosed(c) && (c.ClosedDate ?? c.ModifiedDate) >= since)
            .OrderByDescending(Hits).ThenByDescending(c => c.ClosedDate ?? c.ModifiedDate).Take(MaxClosed).ToList();
        x.Detailed = x.Meeting.Concat(x.Open.Where(c => Named(text, c)).Take(MaxDetailed)).ToList();
        return x;
    }

    static bool Named(string text, Case c)
    {
        if (c == null || text == "") return false;
        if (!string.IsNullOrWhiteSpace(c.Number) && text.Contains(c.Number.Trim().ToLowerInvariant())) return true;
        var name = (c.Name ?? "").Trim().ToLowerInvariant();
        return name.Length >= 4 && text.Contains(name);
    }

    static string D(DateTime? d) => d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "";

    static string Short(Case c, bool cs) => WorkItemInbox.ProjectLabel(c)
        + $" [{c.Status?.Code}]"
        + (string.IsNullOrWhiteSpace(c.Goal) ? "" : "; goal: " + One(c.Goal, 200))
        + (c.Owner == null ? "" : "; leader: " + c.Owner.Name)
        + (string.IsNullOrWhiteSpace(c.Sponsor) ? "" : "; sponsor: " + c.Sponsor)
        + (c.EstimatedFinish.HasValue ? "; finish " + D(c.EstimatedFinish) : "");

    static string Closed(Case c, bool cs) => WorkItemInbox.ProjectLabel(c) + $" [{c.Status?.Code}"
        + (c.ClosedDate.HasValue ? " " + D(c.ClosedDate) : "") + "]"
        + (string.IsNullOrWhiteSpace(c.ReasonCanceled) ? "" : "; why: " + One(c.ReasonCanceled, 200))
        + (string.IsNullOrWhiteSpace(c.Goal) ? "" : "; goal: " + One(c.Goal, 150));

    static string One(string s, int max)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(WorkItemInbox.Plain(s ?? "", max * 2) ?? "", @"\s+", " ").Trim();
        return t.Length <= max ? t : t.Substring(0, max) + "…";
    }

    public static Dictionary<string, string> Values(AppDatabase db, Meeting m, Candidates x)
    {
        var tenant = MeetingCases.TenantOf(m);
        var cs = Lang.CsOf(tenant);
        Dictionary<string, string> v;
        if (x.Detailed.Count == 1 && x.Meeting.Count == 1)
            v = PlanAi.Values(db, x.Detailed[0], m.Transcript, m.Name);
        else
        {
            v = PlanAi.Values(db, null, m.Transcript, m.Name);
            var keys = new[] { "project", "process", "sponsor", "owner", "goal", "milestones", "tasks", "handoffs", "risks", "decisions", "meetings" };
            var parts = keys.ToDictionary(k => k, k => new List<string>());
            foreach (var c in x.Detailed)
            {
                var pv = PlanAi.Values(db, c, m.Transcript, m.Name);
                foreach (var k in keys)
                    if (pv.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
                        parts[k].Add(k == "project" ? val : "[" + WorkItemInbox.ProjectLabel(c) + "] " + val);
                if (!v.ContainsKey("disciplines") && pv.TryGetValue("disciplines", out var dis)) v["disciplines"] = dis;
            }
            foreach (var k in keys) v[k] = string.Join("\n\n", parts[k]);
            if (x.Meeting.Count == 0)
                v["project"] = "GENERAL MEETING (no project of its own, e.g. of the management team). Assign every proposal to the project it is about (payload.project), or propose a new project (PROJECT) or reopening a closed one (REOPEN)."
                    + (v["project"] == "" ? "" : "\n\n" + "Projects named in the transcript:\n" + v["project"]);
            else
                v["project"] = "MEETING OF MORE PROJECTS: " + string.Join(", ", x.Meeting.Select(WorkItemInbox.ProjectLabel)) + "\n\n" + v["project"];
            if (!v.ContainsKey("disciplines") || v["disciplines"] == "")
            {
                v["disciplines"] = string.Join("; ", TenantConfig.Of(tenant, db.DisciplineSet).ToList().OrderBy(d => d.Order).Select(d => $"{d.Code} = {d.Name}"));
            }
            v["people"] = string.Join("; ", Load.PeopleOf(db, tenant).OrderBy(e => e.Name).Select(e => e.Name + (e.Discipline != null ? $" ({e.Discipline.Code})" : "")));
        }
        v["language"] = "English";
        v["meetingProjects"] = x.Meeting.Count == 0 ? "none (a general meeting)" : string.Join(", ", x.Meeting.Select(WorkItemInbox.ProjectLabel));
        v["projects"] = string.Join("\n", x.Open.Select(c => "- " + Short(c, cs)));
        v["closedProjects"] = string.Join("\n", x.Closed.Select(c => "- " + Closed(c, cs)));
        var lists = "Projects of the meeting: " + v["meetingProjects"]
            + "\n\n" + "Other open projects of the company (number, name, state, goal, leader): "
            + (x.Open.Count == 0 ? "none" : "\n" + v["projects"])
            + "\n\n" + "Projects closed in the last 12 months (REOPEN only): "
            + (x.Closed.Count == 0 ? "none" : "\n" + v["closedProjects"])
            + "\n\n" + "Every proposal names its project in payload.project (number, else exact name). A proposal for a project proposed in this answer has payload.newProject = the ref of that PROJECT proposal and no project. A new requirement that fits no project is a PROJECT proposal (payload: ref, name, sponsor, goal, request = the requirement as said, process, owner = the leader, start, finish).";
        var tid2 = tenant?.Id;
        var apps = db.ProductSet.Where(a => a.Tenant.Id == tid2).Select(a => a.Name).ToList().OrderBy(n => n).ToList();
        if (apps.Count > 1) lists += "\n" + "Products for a new project (payload.application): " + string.Join("; ", apps);
        v["projectLists"] = lists;

        v["project"] = (v.TryGetValue("project", out var p) ? p : "") + "\n\n" + lists;
        return v;
    }

    public static Case Resolve(Candidates x, ProposalKind kind, JsonElement payload)
    {
        if (kind == ProposalKind.PROJECT) return null;
        var said = payload.ValueKind == JsonValueKind.Object ? Proposals.Any(payload, "project", "projectNumber", "projectName", "case") : "";
        if (Proposals.Any(payload, "newProject") != "" && said == "") return null;

        var pool = kind == ProposalKind.REOPEN ? x.Closed.Concat(x.Meeting.Where(IsClosed)).ToList() : x.Meeting.Concat(x.Open).Concat(x.Closed).ToList();
        if (said != "")
        {
            var s = said.Trim().ToLowerInvariant();
            var found = pool.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Number) && c.Number.Trim().ToLowerInvariant() == s)
                ?? pool.FirstOrDefault(c => (c.Name ?? "").Trim().ToLowerInvariant() == s)
                ?? pool.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Number) && s.StartsWith(c.Number.Trim().ToLowerInvariant() + " "))
                ?? pool.FirstOrDefault(c => (c.Name ?? "").Length >= 4 && s.Contains((c.Name ?? "").Trim().ToLowerInvariant()));
            if (found != null) return found;
        }
        return kind != ProposalKind.REOPEN && x.Meeting.Count == 1 && said == "" ? x.Meeting[0] : null;
    }
}
