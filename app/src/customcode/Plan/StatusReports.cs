namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using Jetveo.Runtime.Api.Documents;

public static class StatusReports
{
    public const string StatusKind = "STATUS";
    public const string StatusPrefix = "ST";
    public const string SummaryKind = "SUMMARY_EN";

    public sealed class Row
    {
        public string Code = "", Name = "", Priority = "", Responsible = "", Term = "", NewTerm = "", Status = "";
        public bool Moved;

        public string RowKind = "";
        public List<string> Cells = new List<string>();
    }

    public sealed class StatusModel
    {
        public string Project = "", Number = "", Company = "", Owner = "", TodayLabel = "", Generated = "", Title = "";
        public int CurrentIndex = 2;
        public List<string> Weeks = new List<string>();
        public List<Row> Rows = new List<Row>();
        public List<(string Name, string Short)> Team = new List<(string Name, string Short)>();
        public string Absence = "";
    }

    public static string Cell(DateTime? start, DateTime? originalDue, DateTime? due, bool open, DateTime week, DateTime today)
    {
        var d = due ?? start; var s = start ?? d;
        if (!s.HasValue || !d.HasValue) return "";
        var w = Load.Monday(week); var now = Load.Monday(today);
        var a = Load.Monday(s.Value); var b = Load.Monday(d.Value); if (b < a) b = a;
        var o = originalDue.HasValue ? Load.Monday(originalDue.Value) : b;
        if (o < a) o = a;
        var planEnd = o < b ? o : b;
        if (w >= a && w <= planEnd) return "plan";
        if (o < b && w > o && w <= b) return "ext";
        if (open && w > b && w <= now) return "late";
        return "";
    }

    public static StatusModel Build(AppDatabase db, IBusinessContext ctx, Case c, DateTime day)
    {
        var tenant = c.Tenant; var cz = Lang.CsOf(tenant);
        var m = new StatusModel
        {
            Project = c.Name ?? "", Number = c.Number ?? "", Company = c.Company?.Name ?? "", Owner = c.Owner?.Name ?? "",
            TodayLabel = ActionList.TodayLabel(cz, day), Generated = Lang.Stamp(cz, DateTime.Now),
            Title = $"Status {Lang.WeekYear(cz, day)}",
        };
        for (var i = 0; i < ActionList.GridWeeks; i++) m.Weeks.Add(PlanCalendar.IsoWeek(ActionList.GridWeek(day, i)).ToString());
        var rows = ActionList.Rows(db, ctx, c, day).ToList()
            .OrderBy(w => w.Priority?.Rank ?? 99).ThenBy(w => ActionList.CodeKey(w.Code)).ToList();
        foreach (var w in rows)
        {
            var open = WorkItems.IsOpen(w);
            var r = new Row
            {
                Code = w.Code ?? "", Name = w.Name ?? "", Priority = WorkItems.PriorityLabel(db, tenant, w.Priority),
                Responsible = WorkItems.Responsible(w), Term = ActionList.Term(cz, w), NewTerm = ActionList.NewTerm(cz, w),
                Status = string.IsNullOrWhiteSpace(w.StatusNote) ? (w.State?.Name ?? "") : w.StatusNote.Trim(),
                RowKind = w.State == WorkItemState.DONE ? "done" : w.State == WorkItemState.DISMISSED ? "canceled" : "",
            };
            r.Moved = r.NewTerm != "";
            for (var i = 0; i < ActionList.GridWeeks; i++)
                r.Cells.Add(Cell(w.StartDate, w.OriginalDueDate, w.DueDate, open, ActionList.GridWeek(day, i), day));
            m.Rows.Add(r);
        }
        var people = new List<Employee>();
        if (c.Owner != null) people.Add(c.Owner);
        people.AddRange(c.Team ?? new List<Employee>());
        foreach (var w in rows)
        {
            if (w.Assignee != null) people.Add(w.Assignee);
            people.AddRange((w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null));
        }
        m.Team = people.GroupBy(p => p.Id).Select(g => g.First()).OrderBy(p => p.Name).Select(p => (p.Name ?? "", WorkItems.Initials(p))).ToList();
        m.Absence = ActionList.TeamAbsence(cz, db, c, day);
        return m;
    }

    public static byte[] Pdf(string html) =>
        App.Tools.Pdf.GenerateFromHtml(html, paperSize: PdfTool.PaperSize.A4, orientation: PdfTool.Orientation.Landscape);

    public static byte[] TryPdf(Func<byte[]> make, string what)
    {
        try { return make(); }
        catch (Exception ex) { App.Log.Warning($"[Documents] {what}: the PDF could not be made - {ex.Message}"); return null; }
    }

    public static CaseDocument CreateStatus(AppDatabase db, IBusinessContext ctx, Case c, DateTime day)
    {
        if (c == null) throw new BusinessException("Choose a project.");
        StatusModel model; string html;
        using (CaseDocuments.InTenantLanguage(c.Tenant)) { model = Build(db, ctx, c, day); html = AppTemplates.WeeklyStatus.Render(model); }
        var file = $"{FileStem(c)}-{Lang.Week(Lang.CsOf(c.Tenant), day)}-{PlanCalendar.IsoYear(day)}.pdf";
        return SaveDocument(db, c, StatusKind, StatusPrefix, model.Title, html, TryPdf(() => Pdf(html), $"{c.Name} {model.Title}"), file);
    }

    [ThreadStatic] static Dictionary<Guid, (string Name, byte[] Content)> made;
    static Dictionary<Guid, (string Name, byte[] Content)> Made => made ??= new Dictionary<Guid, (string Name, byte[] Content)>();

    public static CaseDocument SaveDocument(AppDatabase db, Case c, string kind, string prefix, string name, string html, byte[] pdf, string fileName)
    {
        var cid = c.Id;
        var n = db.CaseDocumentSet.Count(d => d.Case.Id == cid && d.Number.StartsWith(prefix)) + 1;
        var doc = db.CaseDocumentSet.Add(new CaseDocument { Case = c, Tenant = c.Tenant, State = CaseDocumentState.DRAFT, Name = name, Kind = kind, Number = $"{prefix}-{n:000}", Body = html, SentTo = "" });
        db.SaveChanges();
        if (pdf != null && pdf.Length > 0) { doc.File.AddRevision(fileName, pdf); db.SaveChanges(); Made[doc.Id] = (fileName, pdf); }
        else App.Log.Warning($"[Documents] {doc.Number}: the PDF tool returned {(pdf == null ? "null" : "0 bytes")} - the document has no PDF");
        return doc;
    }

    static string FileStem(Case c)
    {
        var raw = string.IsNullOrWhiteSpace(c.Number) ? (c.Name ?? "project") : c.Number;
        var clean = new string(raw.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '-').ToArray()).Trim('-');
        return clean.Length > 40 ? clean.Substring(0, 40) : (clean == "" ? "project" : clean);
    }

    public static CaseReporting SettingsOf(AppDatabase db, Case c)
    {
        if (c == null) return null;
        var cid = c.Id;
        return db.CaseReportingSet.FirstOrDefault(x => x.Case.Id == cid);
    }

    public static CaseReporting EnsureSettings(AppDatabase db, Case c) =>
        SettingsOf(db, c) ?? db.CaseReportingSet.Add(new CaseReporting { Case = c, WeeklyStatus = false, WeeklySummary = false, WeekDay = 5, Hour = 7, StatusRecipients = "", SummaryRecipients = "", LastStatusWeek = "", LastSummaryWeek = "" });

    public static string SettingsText(AppDatabase db, Case c)
    {
        var s = SettingsOf(db, c);
        if (s == null || (!s.WeeklyStatus && !s.WeeklySummary)) return "The weekly status and summary are not created automatically (Report settings).";
        string[] days = (new[] { "", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" });
        var when = $"{(s.WeekDay >= 1 && s.WeekDay <= 7 ? days[s.WeekDay] : "?")} {s.Hour}:00";
        var none = "no recipients";
        var a = s.WeeklyStatus ? $"status {when} → {(string.IsNullOrWhiteSpace(s.StatusRecipients) ? none : s.StatusRecipients)}" : "status off";
        var b = s.WeeklySummary ? $"{"English summary"} {when} → {(string.IsNullOrWhiteSpace(s.SummaryRecipients) ? none : s.SummaryRecipients)}" : "English summary off";
        var auto = !s.AutoSend ? "The leader reviews it and sends it with Send."
            : (Scope.TenantOf(db, c)?.AutoSendStatus ?? false) ? "It goes out automatically without a review (when that fails, it waits for the leader's review)."
            : "Automatic sending is on for the project, but the company does not send automatically (Settings › Modules › Mail › Automatic reports) - the leader reviews it and sends it.";
        return $"A draft is created every week: {a}; {b}. {auto}";
    }

    public static string WeekKey(DateTime d) => $"{PlanCalendar.IsoYear(d)}-{PlanCalendar.IsoWeek(d):00}";

    public static bool Due(long weekDay, long hour, string lastWeek, DateTime now)
    {
        var dow = ((int)now.DayOfWeek + 6) % 7 + 1;
        if (weekDay < 1 || weekDay > 7) weekDay = 5;
        if (dow < weekDay || (dow == weekDay && now.Hour < hour)) return false;
        return lastWeek != WeekKey(now);
    }

    public static string RunWeekly(AppDatabase db, IBusinessContext ctx, DateTime now)
    {
        var made = Weekly(db, ctx, now, null, false);
        return made.Count == 0 ? "No drafts to create." : "Drafts: " + string.Join(", ", made);
    }

    public static string RunNow(AppDatabase db, IBusinessContext ctx)
    {
        if (!Access.IsManager(db, ctx)) throw new BusinessException(App.Translations.StatusNowManagersOnly);
        var t = TenantContext.Current(db, ctx);
        if (t == null) throw new BusinessException("Choose a tenant.");
        var made = Weekly(db, ctx, DateTime.Now, t, true);
        App.Log.Info($"[Status] now ({ctx.User.Name}, {t.Code}): " + (made.Count == 0 ? "nothing" : string.Join(", ", made)));
        if (made.Count == 0) return App.Translations.StatusNowNone;

        return string.Format(App.Translations.StatusNowDone, made.Count) + "\n" + string.Join("\n", made.Select(x => x.Replace(SentSuffix, " (sent automatically)").Replace(ReviewSuffix, " (waiting for the leader's review)")));
    }

    const string SentSuffix = " (sent automatically)";
    const string ReviewSuffix = " (ke kontrole)";

    static List<string> Weekly(AppDatabase db, IBusinessContext ctx, DateTime now, Tenant only, bool force)
    {
        var made = new List<string>();
        foreach (var s in db.CaseReportingSet.Where(x => x.WeeklyStatus || x.WeeklySummary).ToList())
        {
            var c = s.Case;
            if (c == null || !WorkItemInbox.IsLive(c)) continue;
            if (only != null && Scope.TenantOf(db, c)?.Id != only.Id) continue;
            try
            {
                if (s.WeeklyStatus && (force || Due(s.WeekDay, s.Hour, s.LastStatusWeek, now)))
                {
                    var d = CreateStatus(db, ctx, c, now);
                    s.LastStatusWeek = WeekKey(now);
                    db.SaveChanges();
                    made.Add($"{c.Name}: {d.Number}" + Deliver(db, ctx, s, c, d, now));
                }
                if (s.WeeklySummary && (force || Due(s.WeekDay, s.Hour, s.LastSummaryWeek, now)))
                {
                    var d = ManagementSummary.Create(db, c, now, true);
                    s.LastSummaryWeek = WeekKey(now);
                    db.SaveChanges();
                    made.Add($"{c.Name}: {d.Number}" + Deliver(db, ctx, s, c, d, now));
                }
                db.SaveChanges();
            }
            catch (Exception ex) { App.Log.Warning($"[Status] {c.Name}: {ex.Message}"); }
        }
        return made;
    }

    public static bool AutoSendOn(bool tenantSwitch, bool projectSwitch) => tenantSwitch && projectSwitch;

    public static string Deliver(AppDatabase db, IBusinessContext ctx, CaseReporting s, Case c, CaseDocument d, DateTime now)
    {
        var tenant = Scope.TenantOf(db, c);
        if (AutoSendOn(tenant?.AutoSendStatus ?? false, s?.AutoSend ?? false))
        {
            var why = "";
            var to = RecipientsFor(db, d);
            (string Name, byte[] Content)? pdf = Made.TryGetValue(d.Id, out var m) ? m : null;
            Made.Remove(d.Id);
            if (pdf == null && (d.File == null || !d.File.HasAnyRevision())) why = "the document has no PDF";
            else if (Addresses(to).Count == 0) why = "no recipients in the report settings";
            else if (Util.SmtpMailer.ForTenant(tenant) == null) why = $"mail is not set up for the company {tenant?.Code} (Settings › Modules › Mail)";
            else
            {
                try
                {
                    var sent = Send(db, ctx, d, to, fresh: false, pdf: pdf);
                    db.SaveChanges();
                    Inform(db, c, d, now);
                    db.SaveChanges();
                    App.Log.Info($"[Status] {c.Name}: {d.Number} sent automatically - {sent}");
                    return SentSuffix;
                }
                catch (Exception ex) { why = ex.InnerException?.Message ?? ex.Message; }
            }
            App.Log.Warning($"[Status] {c.Name}: {d.Number} not sent automatically ({why}) - the leader reviews and sends it.");
        }
        AskToSend(db, c, d, now);
        db.SaveChanges();
        return ReviewSuffix;
    }

    static void Inform(AppDatabase db, Case c, CaseDocument d, DateTime now)
    {
        var t = c.Tenant;
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = "doc:auto:" + d.Id, Kind = WorkItemKind.TASK, Project = c, Assignee = c.Owner, Tenant = t, Due = now.Date,
            Severity = Severity.INFO,
            Title = $"Status sent automatically: {d.Number} {d.Name}",
            Body = $"{d.Name} of the project {c.Name} was sent automatically (without review) to: {d.SentTo}. It is in the project's Documents.",
        });
    }

    static void AskToSend(AppDatabase db, Case c, CaseDocument d, DateTime now)
    {
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = "doc:send:" + d.Id, Kind = WorkItemKind.TASK, Project = c, Assignee = c.Owner, Tenant = c.Tenant, Due = now.Date,
            Severity = Severity.INFO,
            Title = $"Review and send: {d.Number} {d.Name}",
            Body = $"The draft {d.Name} of the project {c.Name} is ready in the project's Documents. Review it and send it with Send.",
        });
    }

    public static string RecipientsFor(AppDatabase db, CaseDocument d)
    {
        var s = SettingsOf(db, d?.Case);
        if (s == null) return "";
        return d.Kind == SummaryKind ? (s.SummaryRecipients ?? "") : (s.StatusRecipients ?? "");
    }

    public static List<string> Addresses(string list) =>
        (list ?? "").Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Contains("@")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static string Send(AppDatabase db, IBusinessContext ctx, CaseDocument d, string recipients, bool fresh = true, (string Name, byte[] Content)? pdf = null,
        string cc = null, string subjectOverride = null, string htmlOverride = null)
    {
        if (d == null) throw new BusinessException("No document.");
        if (pdf == null && (d.File == null || !d.File.HasAnyRevision())) throw new BusinessException("The document has no PDF to send.");
        var to = Addresses(recipients);
        if (to.Count == 0) throw new BusinessException("Enter at least one recipient e-mail address.");
        var c = d.Case;

        if (c == null) return SendOfMeeting(db, ctx, d, to, pdf, cc, subjectOverride, htmlOverride);

        var mailer = Util.SmtpMailer.Require(Scope.TenantOf(db, c));
        var english = d.Kind == SummaryKind;

        if (fresh && (d.Kind == StatusKind || english) && !string.IsNullOrWhiteSpace(d.Body))
        {
            var current = d.File.GetLatestRevision();
            var again = App.Tools.Pdf.GenerateFromHtml(d.Body, paperSize: PdfTool.PaperSize.A4);
            d.File.AddRevision(current.FileName, again);
        }
        var file = pdf ?? (d.File.GetLatestRevision().FileName, d.File.GetLatestRevision().Content);
        var subject = $"{c.Name} – management summary ({d.Name})";
        var body = $"<p>Hello,</p><p>please find attached the management summary of the project <b>{CaseDocuments.Html(c.Name)}</b> ({CaseDocuments.Html(d.Name)}).</p><p>{CaseDocuments.Html(c.Owner?.Name ?? "")}</p>";
        if (!string.IsNullOrWhiteSpace(subjectOverride)) subject = subjectOverride.Trim();
        if (!string.IsNullOrWhiteSpace(htmlOverride)) body = htmlOverride;
        var replyTo = c.Owner?.Account?.Email;
        mailer.SendMassHtmlEmail(to, subject, body, new[] { file }, string.IsNullOrWhiteSpace(replyTo) || !replyTo.Contains("@") ? null : replyTo, cc);
        d.SentAt = DateTime.Now;
        d.SentTo = string.Join(", ", to);
        CaseDocuments.SetState(d, CaseDocumentState.SENT);
        var key = "doc:send:" + d.Id;
        foreach (var item in db.WorkItemSet.Where(x => x.Key == key && x.State == WorkItemState.OPEN).ToList())
        {
            item.State = WorkItemState.DONE; item.Reason = "sent"; item.ClosedAt = DateTime.Now; item.ClosedBy = ctx?.User?.Name ?? WorkItemInbox.SystemCloser;
        }
        return $"Sent: {d.SentTo}";
    }

    static string SendOfMeeting(AppDatabase db, IBusinessContext ctx, CaseDocument d, List<string> to, (string Name, byte[] Content)? pdf, string cc, string subjectOverride, string htmlOverride)
    {
        var tenant = CaseDocuments.TenantOf(d) ?? Scope.TenantOf(db, d);
        var mailer = Util.SmtpMailer.Require(tenant);
        var file = pdf ?? (d.File.GetLatestRevision().FileName, d.File.GetLatestRevision().Content);
        var subject = string.IsNullOrWhiteSpace(subjectOverride) ? (d.Name ?? d.Number ?? "") : subjectOverride.Trim();
        var body = !string.IsNullOrWhiteSpace(htmlOverride) ? htmlOverride
            : $"<p>Hello,</p><p>please find attached {CaseDocuments.Html(d.Name)}.</p>";
        var sender = ctx == null ? null : TenantContext.EmployeeOf(db, ctx);
        var replyTo = DocumentMail.EmailOf(sender);
        mailer.SendMassHtmlEmail(to, subject, body, new[] { file }, string.IsNullOrWhiteSpace(replyTo) || !replyTo.Contains("@") ? null : replyTo, cc);
        d.SentAt = DateTime.Now;
        d.SentTo = string.Join(", ", to);
        CaseDocuments.SetState(d, CaseDocumentState.SENT);
        return $"Sent: {d.SentTo}";
    }
}
