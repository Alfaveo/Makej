namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jetveo.Runtime.Api.Documents;

public static class ManagementSummary
{
    public const string Kind = StatusReports.SummaryKind;
    public const string Prefix = "MS";
    public const string PromptCode = "SUMMARY_EN";

    public sealed class MilestoneRow
    {
        public string Code = "", Name = "", Due = "", Forecast = "", Reserve = "", State = "";

        public DateTime? DueDate, ForecastDate;

        public string Tone = "";
    }

    public sealed class RiskRow { public string Title = "", Level = "", Mitigation = "", Owner = ""; }

    public sealed class Model
    {
        public string Project = "", Number = "", Company = "", Leader = "", Date = "", Week = "", State = "", StateTone = "";
        public string CurrentGate = "", NextMilestone = "";
        public int OpenTasks, DoneThisWeek, Overdue, Critical;
        public List<MilestoneRow> Milestones = new List<MilestoneRow>();
        public List<RiskRow> Risks = new List<RiskRow>();
        public List<string> Decisions = new List<string>();

        public string StatusHtml = "", DecisionsHtml = "";
        public string Generated = "";
    }

    static string D(DateTime? d) => d.HasValue ? d.Value.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : "–";

    public static (string Text, string Tone) StateEn(string state) => state switch
    {
        Portfolio.Late => ("Late", "late"),
        Portfolio.Conflict => ("Capacity conflict", "risk"),
        Portfolio.AtRisk => ("At risk", "risk"),
        _ => ("On track", "ok"),
    };

    public static (string Text, string Tone) MilestoneState(bool reached, DateTime? due, DateTime? forecast, long? reserve, DateTime today)
    {
        if (reached) return ("Reached", "done");

        switch (Jeopardy.Milestone(due, forecast, reserve, today))
        {
            case Jeopardy.Level.Late:
                return due.HasValue && due.Value.Date < today.Date ? ("Overdue", "late") : ("Forecast after the date", "late");
            case Jeopardy.Level.Tight:
                return ("Tight reserve", "risk");
            default:
                return ("On track", "ok");
        }
    }

    public static Model Facts(AppDatabase db, Case c, DateTime day)
    {
        var today = day.Date;
        var (st, tone) = StateEn(Portfolio.State(db, c));
        var m = new Model
        {
            Project = c.Name ?? "", Number = c.Number ?? "", Company = c.Company?.Name ?? "", Leader = c.Owner?.Name ?? "",
            Date = D(today), Week = $"CW {PlanCalendar.IsoWeek(today)}/{PlanCalendar.IsoYear(today)}", State = st, StateTone = tone,
            CurrentGate = Portfolio.CurrentGateText(db, c), Generated = DateTime.Now.ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        };
        var next = Gates.NextMilestone(db, c);
        m.NextMilestone = next == null ? "" : $"{next.Code} {next.Name} – {D(next.DueDate)}".Trim();
        foreach (var x in ProjectPlan.Milestones(db, c).OrderBy(x => x.DueDate ?? DateTime.MaxValue).ThenBy(x => x.Order))
        {
            var (t, k) = MilestoneState(x.ReachedAt != null, x.DueDate, x.Forecast, x.SlackDays, today);
            m.Milestones.Add(new MilestoneRow
            {
                Code = x.Code ?? "", Name = x.Name ?? "", Due = D(x.DueDate), Forecast = x.ReachedAt != null ? D(x.ReachedAt) : D(x.Forecast),
                DueDate = x.DueDate, ForecastDate = x.ReachedAt ?? x.Forecast,
                Reserve = x.ReachedAt != null || !x.SlackDays.HasValue ? "–" : $"{x.SlackDays} d", State = t, Tone = k,
            });
        }
        var tasks = ProjectPlan.Tasks(db, c);
        var monday = Load.Monday(today);
        m.OpenTasks = tasks.Count(WorkItems.IsOpen);
        m.Overdue = tasks.Count(w => WorkItems.IsOpen(w) && w.DueDate.HasValue && w.DueDate.Value.Date < today);
        m.Critical = tasks.Count(w => WorkItems.IsOpen(w) && w.Critical);
        m.DoneThisWeek = tasks.Count(w => w.State == WorkItemState.DONE && w.ClosedAt >= monday);
        foreach (var r in Risks.Open(db, c).OrderBy(r => r.Level?.Code == "CRITICAL" ? 0 : r.Level?.Code == "HIGH" ? 1 : r.Level?.Code == "MEDIUM" ? 2 : 3))
            m.Risks.Add(new RiskRow { Title = r.Title ?? "", Level = r.Level?.Code ?? "", Mitigation = r.Mitigation ?? "", Owner = r.Owner?.Name ?? "" });

        foreach (var x in m.Milestones.Where(x => x.Tone == "late"))
            m.Decisions.Add($"Milestone {x.Code} {x.Name}: {x.State.ToLowerInvariant()} (due {x.Due}, forecast {x.Forecast}) – accept a new date or add capacity.");
        var cid = c.Id; var open = WorkItemState.OPEN; var conflict = WorkItemKind.CAPACITY_CONFLICT;
        foreach (var w in db.WorkItemSet.Where(x => x.Case.Id == cid && x.State == open && x.Kind == conflict).ToList().GroupBy(x => x.Title).Select(g => g.First()).Take(5))
            m.Decisions.Add("Capacity conflict: " + w.Title);
        foreach (var r in Risks.Open(db, c).Where(r => Risks.IsHigh(r) && string.IsNullOrWhiteSpace(r.Mitigation)))
            m.Decisions.Add($"Risk without mitigation ({r.Level?.Code}): {r.Title}");
        var proposed = ProposalState.PROPOSED; var decision = ProposalKind.DECISION;
        foreach (var p in db.ProposalSet.Where(p => p.Case.Id == cid && p.State == proposed && p.Kind == decision).ToList())
            m.Decisions.Add("Proposed decision awaiting approval: " + p.Title);
        return m;
    }

    public static string FactsText(Model m)
    {
        var lines = new List<string>
        {
            $"Project: {m.Project} {m.Number}", $"Date: {m.Date} ({m.Week})", $"State: {m.State}", $"Current gate: {m.CurrentGate}",
            $"Next milestone: {m.NextMilestone}", $"Open tasks: {m.OpenTasks}, overdue: {m.Overdue}, without reserve: {m.Critical}, done this week: {m.DoneThisWeek}",
            "Milestones:",
        };
        lines.AddRange(m.Milestones.Select(x => $"- {x.Code} {x.Name}: due {x.Due}, forecast {x.Forecast}, reserve {x.Reserve}, {x.State}"));
        lines.Add("Open risks:");
        lines.AddRange(m.Risks.Select(r => $"- [{r.Level}] {r.Title}; mitigation: {(r.Mitigation == "" ? "none" : r.Mitigation)}"));
        lines.Add("Decisions needed:");
        lines.AddRange(m.Decisions.Select(d => "- " + d));
        return string.Join("\n", lines);
    }

    const string Schema = "{\"type\":\"object\",\"properties\":{\"status\":{\"type\":\"string\"},\"decisions\":{\"type\":\"string\"}},\"required\":[\"status\",\"decisions\"]}";

    public const string Placeholder = "<p><em>(Write the status of the project in 3-5 sentences.)</em></p>";

    static AiCallLog Narrate(AppDatabase db, Case c, Model m)
    {
        m.StatusHtml = Placeholder;
        m.DecisionsHtml = m.Decisions.Count == 0 ? "<p>No decision is needed this week.</p>" : "<ul>" + string.Join("", m.Decisions.Select(d => "<li>" + CaseDocuments.Html(d) + "</li>")) + "</ul>";
        if (!AiService.IsConfigured(db, c.Tenant, PromptCode)) return null;
        var r = AiService.Call(db, c.Tenant, PromptCode, new Dictionary<string, string> { ["facts"] = PlanAi.Fence(FactsText(m)), ["project"] = m.Project }, c,
            "management_summary", "The status narrative and the decisions needed, as HTML paragraphs or lists", Schema);
        if (!r.Ok) { App.Log.Warning($"[Summary] {c.Name}: {r.Error}"); return r.Log; }
        try
        {
            using var doc = JsonDocument.Parse(r.Json != "" ? r.Json : AiService.AnswerJson(r.Log));
            string Get(string k) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            var s = Get("status"); var d = Get("decisions");
            if (!string.IsNullOrWhiteSpace(s)) m.StatusHtml = s;
            if (!string.IsNullOrWhiteSpace(d)) m.DecisionsHtml = d;
        }
        catch (Exception ex) { App.Log.Warning($"[Summary] {c.Name}: AI answer unreadable: {ex.Message}"); }
        return r.Log;
    }

    public static CaseDocument Create(AppDatabase db, Case c, DateTime day, bool useAi)
    {
        if (c == null) throw new BusinessException("Choose a project.");
        var m = Facts(db, c, day);
        var call = useAi ? Narrate(db, c, m) : null;
        if (!useAi) { m.StatusHtml = Placeholder; m.DecisionsHtml = m.Decisions.Count == 0 ? "<p>No decision is needed this week.</p>" : "<ul>" + string.Join("", m.Decisions.Select(d => "<li>" + CaseDocuments.Html(d) + "</li>")) + "</ul>"; }
        var html = AppTemplates.ManagementSummaryEn.Render(m);
        var pdf = StatusReports.TryPdf(() => App.Tools.Pdf.GenerateFromHtml(html, paperSize: PdfTool.PaperSize.A4), $"{c.Name} management summary");
        var name = $"Management summary {m.Week}";
        var doc = StatusReports.SaveDocument(db, c, Kind, Prefix, name, html, pdf, $"management-summary-CW{PlanCalendar.IsoWeek(day)}-{PlanCalendar.IsoYear(day)}.pdf");
        doc.AiCall = call;
        return doc;
    }
}
