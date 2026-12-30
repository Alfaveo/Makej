namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

public static class CaseDocuments
{
    static readonly Regex AiSection = new Regex("<section\\s+data-ai-field=\"([^\"]+)\"\\s*>([\\s\\S]*?)</section>", RegexOptions.IgnoreCase);

    public static bool IsFinal(CaseDocument d) => d != null && (d.State == CaseDocumentState.FINAL || d.State == CaseDocumentState.SENT);

    public static bool IsDraft(CaseDocument d) => d != null && !IsFinal(d);

    public static CaseDocumentState StateOf(bool final, DateTime? sentAt) =>
        sentAt.HasValue ? CaseDocumentState.SENT : final ? CaseDocumentState.FINAL : CaseDocumentState.DRAFT;

    public static void SetState(CaseDocument d, CaseDocumentState state)
    {
        if (d == null || state == null) return;
        if (d.State == CaseDocumentState.SENT) state = CaseDocumentState.SENT;
        if (d.State != state) d.State = state;
        d.Final = state == CaseDocumentState.FINAL || state == CaseDocumentState.SENT;
    }

    public static bool CanCreate(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && Access.Can(ctx, db, Permission.PlanWrite) && Scope.CanView(db, ctx, c) && Access.LeadsProject(db, ctx, c);

    public static bool CanChangeState(AppDatabase db, IBusinessContext ctx, CaseDocument d) =>
        d != null && (d.Case != null ? CanCreate(db, ctx, d.Case) : d.Meeting != null && CanCreateOf(db, ctx, d.Meeting));

    public static bool CanCreateOf(AppDatabase db, IBusinessContext ctx, Meeting m) =>
        m != null && ctx?.User != null && Access.Can(ctx, db, Permission.PlanWrite) && Scope.CanView(db, ctx, m) && Scope.InCurrentTenant(db, ctx, m)
        && (Access.SeesAll(db, ctx) || (m.CreatedBy != null && m.CreatedBy == ctx.User));

    public static Tenant TenantOf(CaseDocument d) => d?.Case?.Tenant ?? MeetingCases.TenantOf(d?.Meeting) ?? d?.Tenant;

    public static string Fill(string body, IDictionary<string, string> values) => Fill(body, values, null);

    public static string Fill(string body, IDictionary<string, string> values, IDictionary<string, string> html) =>
        Regex.Replace(body ?? "", "\\{\\{\\s*([a-zA-Z0-9_.]+)\\s*\\}\\}", m =>
        {
            var key = m.Groups[1].Value.ToLowerInvariant();
            if (html != null && html.TryGetValue(key, out var h)) return h ?? "";
            return values != null && values.TryGetValue(key, out var v) ? Html(v) : m.Value;
        });

    public static string WithoutProject(string body)
    {
        const string token = @"\{\{\s*project\.(?:name|number)\s*\}\}";
        var s = Regex.Replace(body ?? "", @"[ \t]*[·|–][ \t]*(?:project)?[ \t]*" + token, "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(?:project)[ \t]+" + token + @"[ \t]*[·|–]?[ \t]*", "", RegexOptions.IgnoreCase);
        return Regex.Replace(s, token, "", RegexOptions.IgnoreCase);
    }

    public static string Html(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    public static string ReplaceSections(string body, Func<string, string, string> content) =>
        AiSection.Replace(body ?? "", m => $"<section data-ai-field=\"{m.Groups[1].Value}\">{content(m.Groups[1].Value, m.Groups[2].Value.Trim())}</section>");

    public static List<(string Name, string Hint)> Sections(string body) =>
        AiSection.Matches(body ?? "").Cast<Match>().Select(m => (m.Groups[1].Value, m.Groups[2].Value.Trim())).ToList();

    public static Dictionary<string, string> Tokens(Case c)
    {
        var d = new Dictionary<string, string>
        {
        ["case.name"] = c.Name, ["case.number"] = c.Number, ["case.goal"] = c.Goal, ["case.sponsor"] = c.Sponsor,
        ["company"] = c.Company?.Name, ["product"] = c.Product?.Name, ["owner"] = c.Owner?.Name,
        ["today"] = Lang.Date(ProjectWatch.Czech(c.Tenant), DateTime.Today), ["promised"] = Lang.Date(ProjectWatch.Czech(c.Tenant), c.PromisedDate),
        };
        AddProjectTokens(d, c);
        return d;
    }

    public static CaseDocument Create(AppDatabase db, Case c, DocumentTemplate t, bool useAi) => Create(db, null, c, t, useAi);

    public static CaseDocument Create(AppDatabase db, IBusinessContext ctx, Case c, DocumentTemplate t, bool useAi, DateTime? periodFrom = null, DateTime? periodTo = null, Meeting meeting = null)
    {
        using (InTenantLanguage(c?.Tenant ?? MeetingCases.TenantOf(meeting))) return CreateIn(db, ctx, c, t, useAi, periodFrom, periodTo, meeting);
    }

    public static IDisposable InTenantLanguage(Tenant tenant) =>
        Jetveo.Runtime.Api.Localization.LocalizationContext.Acquire(new System.Globalization.CultureInfo("en-US"));

    static CaseDocument CreateIn(AppDatabase db, IBusinessContext ctx, Case c, DocumentTemplate t, bool useAi, DateTime? periodFrom, DateTime? periodTo, Meeting meeting)
    {

        if (t == null || (c == null && meeting == null)) throw new BusinessException("Choose a project and a template.");
        if (c == null) return CreateForMeeting(db, ctx, t, useAi, meeting);
        if (!MeetingMinutes.OfProject(meeting, c)) throw new BusinessException("The meeting is not one of the project's.");

        if (DocumentChoices.IsSummaryEn(t)) return ManagementSummary.Create(db, c, DateTime.Today, true);
        var report = TaskReports.IsTaskReport(t);
        if (report && (!periodFrom.HasValue || !periodTo.HasValue)) throw new BusinessException("Choose the period (from - to).");
        var period = TaskReports.Period(periodFrom, periodTo, DateTime.Today);
        var prefix = string.IsNullOrWhiteSpace(t.NumberPrefix) ? "DOC" : t.NumberPrefix.Trim().TrimEnd('-');
        var cid = c.Id;
        var number = $"{prefix}-{db.CaseDocumentSet.Count(d => d.Case.Id == cid && d.Number.StartsWith(prefix)) + 1:000}";
        var tokens = Tokens(c);
        tokens["document.number"] = number;
        var htmlTokens = HtmlTokens(db, ctx, c);
        TaskReports.AddTokens(db, c, period.From, period.To, tokens, htmlTokens);
        MeetingMinutes.AddTokens(db, c, meeting, tokens, htmlTokens);

        var script = MeetingScript.IsScript(t);
        if (meeting != null && (script || MeetingScript.UsesTokens(t.Body))) MeetingScript.AddTokens(db, ctx, c, meeting, tokens, htmlTokens);
        var prompt = script && meeting != null ? MeetingScript.PromptCode : PlanAi.DocFill;
        var body = Fill(t.Body, tokens, htmlTokens);
        AiCallLog call = null;
        var sections = Sections(body);
        var written = new HashSet<string>();
        if (useAi && sections.Count > 0 && AiService.IsConfigured(db, c.Tenant, prompt))
        {
            var schema = "{\"type\":\"object\",\"properties\":{\"sections\":{\"type\":\"object\"}},\"required\":[\"sections\"]}";
            var values = PlanAi.Values(db, c, body, t.Name);
            values["template"] = t.Name;

            if (report || (t.Body ?? "").IndexOf("tasks.period", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var periodTasks = TaskReports.AiContext(db, c, period.From, period.To);
                values["period.tasks"] = PlanAi.Fence(periodTasks);
                values["project"] = (values.TryGetValue("project", out var p) ? p : "") + "\n\n" + PlanAi.Fence(periodTasks);
            }

            if (meeting != null)
            {
                values["meeting"] = PlanAi.Fence(MeetingMinutes.AiContext(db, meeting));
                values["project"] = (values.TryGetValue("project", out var pm) ? pm : "") + "\n\n" + values["meeting"];
            }
            if (prompt == MeetingScript.PromptCode) MeetingScript.AddAiValues(db, ctx, meeting, values);
            values["sections"] = PlanAi.Fence(string.Join("\n", sections.Select(s => $"{s.Name}: {s.Hint}")));
            var r = AiService.Call(db, c.Tenant, prompt, values, c, "fill_sections", "The text of each section (HTML)", schema);
            call = r.Log;
            if (r.Ok)
            {
                try
                {
                    using var doc = JsonDocument.Parse(r.Json != "" ? r.Json : AiService.AnswerJson(r.Log));
                    var filled = doc.RootElement.GetProperty("sections");
                    foreach (var kv in filled.EnumerateObject())
                        if (kv.Value.ValueKind == JsonValueKind.String) written.Add(kv.Name);
                    body = AiSection.Replace(body, m => filled.TryGetProperty(m.Groups[1].Value, out var v) && v.ValueKind == JsonValueKind.String
                        ? $"<section data-ai-field=\"{m.Groups[1].Value}\">{v.GetString()}</section>" : m.Value);
                }
                catch (Exception ex) { App.Log.Warning($"[Documents] {c.Name}: AI answer unreadable: {ex.Message}"); }
            }
        }

        var fillIn = "<p>" + "Fill in." + "</p>";
        body = AiSection.Replace(body, m => written.Contains(m.Groups[1].Value) ? m.Value : $"<section data-ai-field=\"{m.Groups[1].Value}\">{fillIn}</section>");

        var name = meeting != null && !string.IsNullOrWhiteSpace(meeting.Name) ? t.Name + " – " + meeting.Name.Trim() : t.Name;
        var created = db.CaseDocumentSet.Add(new CaseDocument { Case = c, Tenant = c.Tenant, State = CaseDocumentState.DRAFT, Template = t, Name = name, Kind = t.Kind ?? "", Number = number, Body = body, AiCall = call, SentTo = "",
            PeriodFrom = report ? period.From : (DateTime?)null, PeriodTo = report ? period.To : (DateTime?)null });
        if (meeting != null) created.Meeting = meeting;
        db.SaveChanges();
        byte[] pdf = null;
        try { pdf = Pdf(c.Tenant, t.Name, number, body); }
        catch (Exception ex) { App.Log.Warning($"[Documents] {number}: the PDF tool failed: {ex.Message}"); }
        if (pdf != null && pdf.Length > 0) { created.File.AddRevision(number + ".pdf", pdf); db.SaveChanges(); }
        else App.Log.Warning($"[Documents] {number}: the PDF tool returned no PDF");
        return created;
    }

    static CaseDocument CreateForMeeting(AppDatabase db, IBusinessContext ctx, DocumentTemplate t, bool useAi, Meeting meeting)
    {
        var tenant = MeetingCases.TenantOf(meeting);
        var cz = ProjectWatch.Czech(tenant);
        var prefix = string.IsNullOrWhiteSpace(t.NumberPrefix) ? "DOC" : t.NumberPrefix.Trim().TrimEnd('-');
        var tid = tenant?.Id;
        var number = $"{prefix}-{db.CaseDocumentSet.Count(d => d.Case == null && d.Tenant.Id == tid && d.Number.StartsWith(prefix)) + 1:000}";
        var tokens = new Dictionary<string, string>
        {
            ["document.number"] = number, ["document.date"] = Lang.Date(cz, DateTime.Today), ["today"] = Lang.Date(cz, DateTime.Today), ["week"] = Lang.WeekYear(cz, DateTime.Today),
            ["project.name"] = "", ["project.number"] = "", ["project.owner"] = ((ctx == null ? null : TenantContext.EmployeeOf(db, ctx)) ?? meeting.AiJobBy)?.Name ?? "",
        };
        var htmlTokens = new Dictionary<string, string>();
        MeetingMinutes.AddTokens(db, null, meeting, tokens, htmlTokens);
        var script = MeetingScript.IsScript(t);
        if (script || MeetingScript.UsesTokens(t.Body)) MeetingScript.AddTokens(db, ctx, null, meeting, tokens, htmlTokens);
        var prompt = script ? MeetingScript.PromptCode : PlanAi.DocFill;
        var body = Fill(WithoutProject(t.Body), tokens, htmlTokens);
        AiCallLog call = null;
        var sections = Sections(body);
        var written = new HashSet<string>();
        if (useAi && sections.Count > 0 && AiService.IsConfigured(db, tenant, prompt))
        {
            var schema = "{\"type\":\"object\",\"properties\":{\"sections\":{\"type\":\"object\"}},\"required\":[\"sections\"]}";
            var values = PlanAi.Values(db, null, body, t.Name);
            values["language"] = "English";
            values["template"] = t.Name;
            values["meeting"] = PlanAi.Fence(MeetingMinutes.AiContext(db, meeting));
            values["project"] = values["meeting"];
            if (script) MeetingScript.AddAiValues(db, ctx, meeting, values);
            values["sections"] = PlanAi.Fence(string.Join("\n", sections.Select(s => $"{s.Name}: {s.Hint}")));
            var r = AiService.Call(db, tenant, prompt, values, null, "fill_sections", "The text of each section (HTML)", schema);
            call = r.Log;
            if (r.Ok)
            {
                try
                {
                    using var doc = JsonDocument.Parse(r.Json != "" ? r.Json : AiService.AnswerJson(r.Log));
                    var filled = doc.RootElement.GetProperty("sections");
                    foreach (var kv in filled.EnumerateObject())
                        if (kv.Value.ValueKind == JsonValueKind.String) written.Add(kv.Name);
                    body = AiSection.Replace(body, m => filled.TryGetProperty(m.Groups[1].Value, out var v) && v.ValueKind == JsonValueKind.String
                        ? $"<section data-ai-field=\"{m.Groups[1].Value}\">{v.GetString()}</section>" : m.Value);
                }
                catch (Exception ex) { App.Log.Warning($"[Documents] {meeting.Name}: AI answer unreadable: {ex.Message}"); }
            }
        }
        var fillIn = "<p>" + "Fill in." + "</p>";
        body = AiSection.Replace(body, m => written.Contains(m.Groups[1].Value) ? m.Value : $"<section data-ai-field=\"{m.Groups[1].Value}\">{fillIn}</section>");
        var name = string.IsNullOrWhiteSpace(meeting.Name) ? t.Name : t.Name + " – " + meeting.Name.Trim();
        var created = db.CaseDocumentSet.Add(new CaseDocument { Case = null, Meeting = meeting, Tenant = tenant, State = CaseDocumentState.DRAFT, Template = t, Name = name, Kind = t.Kind ?? "", Number = number, Body = body, AiCall = call, SentTo = "" });
        db.SaveChanges();
        byte[] pdf = null;
        try { pdf = Pdf(tenant, t.Name, number, body); }
        catch (Exception ex) { App.Log.Warning($"[Documents] {number}: the PDF tool failed: {ex.Message}"); }
        if (pdf != null && pdf.Length > 0) { created.File.AddRevision(number + ".pdf", pdf); db.SaveChanges(); }
        else App.Log.Warning($"[Documents] {number}: the PDF tool returned no PDF");
        return created;
    }

    public static byte[] Pdf(Tenant tenant, string title, string number, string body)
    {
        var html = PdfHtml(tenant, title, number, body);
        var footer = DocLook.Footer(tenant, number);
        return footer == null
            ? App.Tools.Pdf.GenerateFromHtml(html, paperSize: PdfTool.PaperSize.A4)
            : App.Tools.Pdf.GenerateFromHtml(html, footerHtml: footer, paperSize: PdfTool.PaperSize.A4, footerExtraMargin: 0.3);
    }

    public static string PdfHtml(Tenant tenant, string title, string number, string body) =>
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + Html(title) + "</title><style>"
        + BaseCss + LoadUi.Css + DocLook.Css(tenant) + "</style></head><body>" + DocLook.Wrap(tenant, title, number, body) + "</body></html>";

    public const string BaseCss =
        "body{font-family:Arial,Helvetica,sans-serif;font-size:12px;color:#1f2937;margin:24px}"
        + "table{border-collapse:collapse;width:100%;margin:6px 0 14px}th,td{border:1px solid #d1d5db;padding:4px 6px;text-align:left;vertical-align:top}"
        + "th{background:#f3f4f6}h2{font-size:18px}h3{font-size:14px;margin:16px 0 6px}" + MeetingScript.OutcomeCss;

    static void AddProjectTokens(Dictionary<string, string> d, Case c)
    {
        d["project.name"] = c.Name; d["project.number"] = c.Number; d["project.owner"] = c.Owner?.Name; d["project.sponsor"] = c.Sponsor;
        d["project.deputy"] = c.Deputy?.Name; d["project.goal"] = c.Goal;
        var cz = ProjectWatch.Czech(c.Tenant);
        d["document.date"] = Lang.Date(cz, DateTime.Today);
        d["week"] = Lang.WeekYear(cz, DateTime.Today);
    }

    public static Dictionary<string, string> HtmlTokens(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var today = DateTime.Today;
        var tasks = ProjectPlan.Tasks(db, c);
        string D(DateTime? x) => Lang.Date(ProjectWatch.Czech(c.Tenant), x);
        string Table(string[] head, IEnumerable<string[]> rows, string empty)
        {
            var list = rows.ToList();
            if (list.Count == 0) return "<p>" + Html(empty) + "</p>";
            return "<table><tr>" + string.Concat(head.Select(h => "<th>" + Html(h) + "</th>")) + "</tr>"
                + string.Concat(list.Select(r => "<tr>" + string.Concat(r.Select(x => "<td>" + Html(x) + "</td>")) + "</tr>")) + "</table>";
        }
        string List(IEnumerable<string> items, string empty)
        {
            var l = items.ToList();
            return l.Count == 0 ? "<p>" + Html(empty) + "</p>" : "<ul>" + string.Concat(l.Select(x => "<li>" + Html(x) + "</li>")) + "</ul>";
        }

        string StateText(string tone) => tone switch { "done" => "done", "late" => "overdue", "risk" => "tight reserve", _ => "on track" };
        var facts = ManagementSummary.Facts(db, c, today);
        var cid = c.Id; var accepted = ProposalState.ACCEPTED; var decision = ProposalKind.DECISION;
        var monday = Load.Monday(today);
        var meeting = db.MeetingSet.Where(m => m.Projects.Any(x => x.Id == cid)).ToList().Where(m => !string.IsNullOrWhiteSpace(m.Summary)).OrderByDescending(m => m.Date).FirstOrDefault();
        string Row(WorkItem w) => (w.Code ?? "") + " " + (w.Name ?? "");
        return new Dictionary<string, string>
        {
            ["milestones.table"] = Table(new[] { "Milestone", "Due", "Forecast", "Reserve", "State" },
                facts.Milestones.Select(m => new[] { (m.Code + " " + m.Name).Trim(), m.DueDate.HasValue ? D(m.DueDate) : "–", m.ForecastDate.HasValue ? D(m.ForecastDate) : "–", m.Reserve, StateText(m.Tone) }), "The project has no milestones."),
            ["risks.table"] = Table(new[] { "Risk", "Level", "Mitigation", "Owner" },
                Risks.Open(db, c).Select(r => new[] { r.Title ?? "", r.Level?.Name ?? "", r.Mitigation ?? "", r.Owner?.Name ?? "" }), "No open risks."),
            ["tasks.open.table"] = Table(new[] { "Task", "Assignee", "Due", "State" },
                tasks.Where(WorkItems.IsOpen).OrderBy(w => w.DueDate ?? DateTime.MaxValue).Select(w => new[] { Row(w), w.Assignee?.Name ?? "", D(w.DueDate), ActionList.StatusText(w) }), "No open tasks."),
            ["tasks.critical.table"] = Table(new[] { "Task", "Assignee", "Due", "Reserve (working days)" },
                tasks.Where(w => WorkItems.IsOpen(w) && w.Critical).OrderBy(w => w.DueDate ?? DateTime.MaxValue).Select(w => new[] { Row(w), w.Assignee?.Name ?? "", D(w.DueDate), w.SlackDays?.ToString() ?? "" }), "No task without reserve."),
            ["tasks.done.list"] = List(tasks.Where(w => w.State == WorkItemState.DONE && w.ClosedAt >= monday).Select(w => Row(w) + (w.Assignee != null ? " (" + w.Assignee.Name + ")" : "")), "No task was completed this week."),
            ["decisions.list"] = List(db.ProposalSet.Where(p => p.Case.Id == cid && p.State == accepted && p.Kind == decision).ToList().OrderByDescending(p => p.DecidedAt).Take(10).Select(p => p.Title ?? ""), "No new decisions."),
            ["handoffs.table"] = CaseUi.HandoffsHtml(db, c),
            ["capacity.table"] = ctx == null ? "" : LoadUi.CapacitiesHtml(db, ctx, c),
            ["meeting.last.summary"] = meeting == null ? "<p>" + Html("The project has no processed meeting yet.") + "</p>"
                : "<h3>" + Html(meeting.Name) + " – " + D(meeting.Date) + "</h3>" + Markdown(meeting.Summary),
        };
    }

    public static string Markdown(string md)
    {

        var sb = new System.Text.StringBuilder();
        string Inline(string x) => Regex.Replace(Html(x), "\\*\\*(.+?)\\*\\*", "<strong>$1</strong>");
        string list = null;
        var para = new List<string>();
        void Flush()
        {
            if (para.Count > 0) { sb.Append("<p>").Append(string.Join("<br>", para.Select(Inline))).Append("</p>"); para.Clear(); }
            if (list != null) { sb.Append("</" + list + ">"); list = null; }
        }
        foreach (var raw in (md ?? "").Replace("\r", "").Split('\n'))
        {
            var l = raw.Trim();
            if (l == "") { Flush(); continue; }
            var h = Regex.Match(l, "^(#{1,6})\\s+(.*)$");
            if (h.Success) { Flush(); sb.Append("<h4>").Append(Inline(h.Groups[2].Value.Trim().Trim('#').Trim())).Append("</h4>"); continue; }
            var ul = Regex.Match(l, "^[-*]\\s+(.*)$");
            var ol = Regex.Match(l, "^\\d+[.)]\\s+(.*)$");
            if (ul.Success || ol.Success)
            {
                var kind = ul.Success ? "ul" : "ol";
                if (para.Count > 0) { sb.Append("<p>").Append(string.Join("<br>", para.Select(Inline))).Append("</p>"); para.Clear(); }
                if (list != kind) { if (list != null) sb.Append("</" + list + ">"); sb.Append("<" + kind + ">"); list = kind; }
                sb.Append("<li>").Append(Inline((ul.Success ? ul : ol).Groups[1].Value)).Append("</li>");
                continue;
            }
            if (list != null) { sb.Append("</" + list + ">"); list = null; }
            para.Add(l);
        }
        Flush();
        return sb.ToString();
    }
}
