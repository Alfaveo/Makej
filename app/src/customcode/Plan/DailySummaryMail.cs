namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

public static class DailySummaryMail
{
    public const long DefaultHour = 7;

    public static long Hour(long hour) => hour < 0 || hour > 23 ? DefaultHour : hour;

    public static long HourOf(Tenant t) => Hour(t?.DailySummaryHour ?? DefaultHour);

    public static bool Due(long hour, DateTime? lastRun, DateTime now) =>
        now.Hour >= Hour(hour) && (!lastRun.HasValue || lastRun.Value.Date < now.Date);

    public static DateTime Since(DateTime? lastSent, DateTime now) => lastSent ?? now.AddDays(-1);

    public sealed class Line
    {
        public string Text = "", Url = "", Note = "";

        public WorkItem Task;

        public string DoneUrl = "", NoteUrl = "";
    }

    public sealed class Section
    {
        public string Title = "";

        public string Footer = "";

        public int? Count;
        public List<Line> Lines = new List<Line>();
    }

    public sealed class Digest
    {
        public Employee Person;
        public Tenant Tenant;
        public string To = "";
        public DateTime Since, Now;

        public bool Changed;

        public bool Links;
        public List<Section> Sections = new List<Section>();

        public List<WorkItem> CoOwnerTasks = new List<WorkItem>();
    }

    static string L(Tenant t, string en, string cs) => ProjectWatch.L(t, en, cs);
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string D(Tenant t, DateTime? d) => d.HasValue ? Lang.Date(Lang.CsOf(t), d.Value) : "–";

    public static string EmailOf(Employee e, Tenant t)
    {
        var a = (e?.Account?.Email ?? "").Trim();
        if (a.Contains("@")) return a;
        var p = (e?.PrivateEmail ?? "").Trim();
        return t != null && t.DailySummaryPrivateEmail && p.Contains("@") ? p : "";
    }

    static bool InTenant(WorkItem w, Tenant t) => w.Tenant != null && w.Tenant.Id == t.Id;

    public static string TaskLabel(WorkItem w)
    {
        var name = string.IsNullOrWhiteSpace(w.Name) ? w.Title : w.Name;
        return (string.IsNullOrWhiteSpace(w.Code) ? "" : w.Code + " ") + (name ?? "");
    }

    static string ProjectNote(Case c) => c == null ? "" : WorkItemInbox.ProjectLabel(c);

    static string TaskUrl(WorkItem w) { try { return App.Urls.Pages.Work_item_detail.Generate(w); } catch { return ""; } }
    static string CaseUrl(Case c) { try { return c == null ? "" : App.Urls.Pages.Case_detail.Generate(c); } catch { return ""; } }
    static string ProposalUrl(Proposal p) { try { return App.Urls.Pages.Proposal_detail.Generate(p); } catch { return ""; } }
    static string MyDayUrl() { try { return App.Urls.Pages.Inbox.Generate(); } catch { return ""; } }

    public static Line TaskLine(WorkItem w, string note) => new Line
    {
        Text = TaskLabel(w), Url = TaskUrl(w), Task = w,
        Note = string.Join(" · ", new[] { ProjectNote(w.Case), note }.Where(x => !string.IsNullOrWhiteSpace(x))),
    };

    static List<Case> Led(AppDatabase db, Tenant t, Employee e)
    {
        var eid = e.Id;
        return db.CaseSet.Where(c => (c.Owner != null && c.Owner.Id == eid) || (c.Deputy != null && c.Deputy.Id == eid)).ToList()
            .Where(c => WorkItemInbox.IsLive(c) && c.Tenant.Id == t.Id).ToList();
    }

    static List<WorkItem> MyTasks(AppDatabase db, Tenant t, Employee e)
    {
        var eid = e.Id;
        return WorkItems.OpenWork(db.WorkItemSet)
            .Where(w => (w.Assignee != null && w.Assignee.Id == eid) || w.CoOwnerPeople.Any(e => e.Id == eid)).ToList()
            .Where(w => InTenant(w, t)).ToList();
    }

    static List<WorkItem> MyInbox(AppDatabase db, Tenant t, Employee e)
    {
        var eid = e.Id; var open = WorkItemState.OPEN; var work = WorkItemKind.WORK;
        return db.WorkItemSet.Where(w => w.State == open && w.Kind != work && w.Assignee != null && w.Assignee.Id == eid).ToList()
            .Where(w => InTenant(w, t)).ToList();
    }

    public static bool HasOpenWork(AppDatabase db, Tenant t, Employee e) => MyTasks(db, t, e).Count > 0 || MyInbox(db, t, e).Count > 0;

    public static Digest Build(AppDatabase db, Tenant t, Employee e, DateTime since, DateTime now)
    {
        var d = new Digest { Person = e, Tenant = t, To = EmailOf(e, t), Since = since, Now = now };
        var today = now.Date; var tomorrow = today.AddDays(1);
        var tasks = MyTasks(db, t, e);
        var eid = e.Id;

        var assigned = new Section { Title = "Newly assigned to you" };
        foreach (var w in tasks.OrderBy(x => x.DueDate ?? DateTime.MaxValue))
        {
            var asAssignee = w.Assignee != null && w.Assignee.Id == eid
                && ((w.AssignedAt.HasValue && w.AssignedAt.Value > since) || (w.CreatedDate > since && !(w.CreatedBy != null && e.Account != null && w.CreatedBy.Id == e.Account.Id && !w.AssignedAt.HasValue)));

            var asOwner = !asAssignee && (w.CoOwnerPeople ?? new List<Employee>()).Any(x => x != null && x.Id == eid) && !WorkItems.CoOwnerTold(w, eid);
            if (asOwner) d.CoOwnerTasks.Add(w);
            if (!asAssignee && !asOwner) continue;
            var role = asAssignee ? "you solve it" : "co-owner";
            assigned.Lines.Add(TaskLine(w, $"{role} · {"due"} {D(t, w.DueDate)}"));
        }

        var led = Led(db, t, e);
        var ledIds = led.Select(c => c.Id).ToHashSet();
        var myIds = tasks.Select(w => w.Id).ToHashSet();
        var shifts = db.WorkItemShiftSet.Where(s => s.CreatedDate > since).ToList()
            .Where(s => s.WorkItem != null && WorkItems.IsOpen(s.WorkItem) && (myIds.Contains(s.WorkItem.Id) || (s.WorkItem.Case != null && ledIds.Contains(s.WorkItem.Case.Id))))
            .OrderBy(s => s.CreatedDate).ToList();
        var moved = new Section { Title = "Due dates moved" };
        foreach (var s in shifts)
        {
            var why = string.IsNullOrWhiteSpace(s.Reason) ? "no reason given" : s.Reason.Trim();
            moved.Lines.Add(TaskLine(s.WorkItem, $"{D(t, s.FromDate)} → {D(t, s.ToDate)} · {why}"));
        }

        var overdueAll = tasks.Where(w => w.DueDate.HasValue && w.DueDate.Value.Date < today).OrderBy(w => w.DueDate).ToList();

        var overdue = new Section { Title = "Overdue" };
        foreach (var w in overdueAll)
        {
            var fresh = w.DueDate.Value.Date >= since.Date;
            overdue.Lines.Add(TaskLine(w, $"{"due"} {D(t, w.DueDate)} · {"late by"} {MyWork.LateBy(Lang.CsOf(t), w.DueDate.Value, today)}"
                + (fresh ? " · " + "newly overdue" : "")));
        }

        var soon = tasks.Where(w => w.DueDate.HasValue && w.DueDate.Value.Date >= today && w.DueDate.Value.Date <= tomorrow).OrderBy(w => w.DueDate).ToList();
        var dueSoon = new Section { Title = "Due today or tomorrow" };
        foreach (var w in soon)
            dueSoon.Lines.Add(TaskLine(w, w.DueDate.Value.Date == today ? "today" : "tomorrow"));
        var soonEntered = soon.Any(w => w.DueDate.Value.Date > since.Date.AddDays(1));

        var inbox = new Section { Title = "New in your Inbox (My day)" };
        foreach (var w in MyInbox(db, t, e).Where(w => w.CreatedDate > since).OrderBy(w => w.CreatedDate))
            inbox.Lines.Add(new Line { Text = string.IsNullOrWhiteSpace(w.Title) ? (w.Name ?? "") : w.Title, Url = TaskUrl(w), Note = ProjectNote(w.Case) });

        var alerts = new Section { Title = "Expert alerts on your projects" };
        var proposals = new Section { Title = "Proposals waiting for your decision" };
        if (led.Count > 0)
        {
            var open = WorkItemState.OPEN; var prefix = ProjectWatch.KeyPrefix;
            foreach (var w in db.WorkItemSet.Where(w => w.State == open && w.Key.StartsWith(prefix) && w.CreatedDate > since).ToList()
                         .Where(w => w.Case != null && ledIds.Contains(w.Case.Id) && (w.Assignee == null || w.Assignee.Id != eid)).OrderBy(w => w.CreatedDate))
                alerts.Lines.Add(new Line { Text = w.Title ?? "", Url = TaskUrl(w), Note = string.Join(" · ", new[] { ProjectNote(w.Case), w.Assignee?.Name }.Where(x => !string.IsNullOrWhiteSpace(x))) });
            var proposed = ProposalState.PROPOSED;
            var waiting = db.ProposalSet.Where(p => p.State == proposed && p.Case != null).ToList().Where(p => ledIds.Contains(p.Case.Id)).ToList();
            foreach (var p in waiting.Where(p => p.CreatedDate > since).OrderBy(p => p.CreatedDate))
                proposals.Lines.Add(new Line { Text = p.Title ?? "", Url = ProposalUrl(p), Note = ProjectNote(p.Case) });
            if (proposals.Lines.Count > 0 && waiting.Count > proposals.Lines.Count)
                proposals.Footer = $"Waiting in total: {waiting.Count}";
        }

        d.Changed = assigned.Lines.Count + moved.Lines.Count + overdue.Lines.Count + inbox.Lines.Count + alerts.Lines.Count + proposals.Lines.Count > 0 || soonEntered;
        foreach (var s in new[] { assigned, overdue, dueSoon, moved, inbox, alerts, proposals })
            if (s.Lines.Count > 0) d.Sections.Add(s);

        if (TenantModules.On(t, TenantModule.Time))
        {
            var na = TimeLogDescriptions.CountFor(db, e, t, today);
            if (na > 0)
                d.Sections.Add(new Section
                {
                    Title = "Time logs without a description", Count = na,
                    Lines = { new Line
                    {
                        Text = $"{na} time log{(na == 1 ? "" : "s")} of the last {TimeLogDescriptions.Days} days without a description",
                        Url = MyDayUrl(),
                        Note = "Fill them in, or confirm the AI proposals, in My day › Time logs without a description.",
                    } },
                });
        }

        if (t.DailySummaryTaskLinks)
            foreach (var l in d.Sections.SelectMany(x => x.Lines).Where(x => x.Task != null && myIds.Contains(x.Task.Id) && TaskLinks.IsHolder(x.Task, e)))
            {
                l.DoneUrl = TaskLinks.Url(db, l.Task, e);
                l.NoteUrl = TaskLinks.Url(db, l.Task, e, true);
                d.Links = true;
            }
        return d;
    }

    static string Logs(int n) => n == 1 ? "entry" : "entries";

    public static string Subject(Digest d) =>
        $"Makej: your daily summary {Lang.Date(false, d.Now)}";

    public static string Html(Digest d)
    {
        var t = d.Tenant;
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Segoe UI,Helvetica,Arial,sans-serif;font-size:14px;color:#1f2937;line-height:1.45\">");
        sb.Append("<p style=\"margin:0 0 12px\">").Append(E($"Hello {d.Person?.Name},")).Append("</p>");
        sb.Append("<p style=\"margin:0 0 16px;color:#4b5563\">").Append(E($"what changed in Makej ({t?.Name}) since {Lang.Day(false, d.Since)} {d.Since:H:mm}:")).Append("</p>");
        foreach (var s in d.Sections)
        {
            sb.Append("<h3 style=\"margin:18px 0 6px;font-size:15px;color:#111827;border-bottom:1px solid #e5e7eb;padding-bottom:4px\">")
              .Append(E(s.Title)).Append(" <span style=\"color:#6b7280;font-weight:normal\">(").Append(s.Count ?? s.Lines.Count).Append(")</span></h3>");
            AppendLines(sb, t, s.Lines);
            if (!string.IsNullOrWhiteSpace(s.Footer)) sb.Append("<p style=\"margin:4px 0 0;color:#6b7280;font-size:13px\">").Append(E(s.Footer)).Append("</p>");
        }
        if (d.Links)
            sb.Append("<p style=\"margin:18px 0 0;color:#6b7280;font-size:13px\">").Append(E("The Done and Note links work without signing in for 30 days, only for you and only for the task they are at.")).Append("</p>");
        sb.Append("<p style=\"margin:24px 0 0;color:#9ca3af;font-size:12px\">").Append(E("You get this summary because you have open tasks in Makej. You can turn it off in your personal data (No daily summary e-mail).")).Append("</p>");
        sb.Append("</div>");
        return AppTemplates.MasterTemplate.Render(sb.ToString());
    }

    public static void AppendLines(StringBuilder sb, Tenant t, List<Line> lines)
    {
        sb.Append("<ul style=\"margin:0;padding-left:18px\">");
        foreach (var l in lines)
        {
            sb.Append("<li style=\"margin:0 0 6px\">");
            if (string.IsNullOrWhiteSpace(l.Url)) sb.Append("<b>").Append(E(l.Text)).Append("</b>");
            else sb.Append("<a href=\"").Append(E(l.Url)).Append("\" style=\"color:#2563eb;font-weight:600;text-decoration:none\">").Append(E(l.Text)).Append("</a>");
            if (!string.IsNullOrWhiteSpace(l.Note)) sb.Append("<br><span style=\"color:#6b7280;font-size:13px\">").Append(E(l.Note)).Append("</span>");
            if (!string.IsNullOrWhiteSpace(l.DoneUrl))
                sb.Append("<br><a href=\"").Append(E(l.DoneUrl)).Append("\" style=\"display:inline-block;margin:4px 6px 0 0;padding:4px 12px;border-radius:4px;background:#16a34a;color:#ffffff;font-size:13px;font-weight:600;text-decoration:none\">")
                  .Append(E("Done")).Append("</a>")
                  .Append("<a href=\"").Append(E(l.NoteUrl)).Append("\" style=\"display:inline-block;margin:4px 0 0;padding:4px 12px;border-radius:4px;border:1px solid #9ca3af;color:#374151;font-size:13px;text-decoration:none\">")
                  .Append(E("Note")).Append("</a>");
            sb.Append("</li>");
        }
        sb.Append("</ul>");
    }

    static List<(TenantMembership Membership, Employee Person)> People(AppDatabase db, Tenant t)
    {
        var tid = t.Id; var active = EmployeeStatus.ACTIVE;
        var list = new List<(TenantMembership, Employee)>();
        var customer = TenantRole.CUSTOMER;
        foreach (var m in db.TenantMembershipSet.Where(m => m.Tenant.Id == tid && m.Active && m.User != null && m.Role != customer).ToList())
        {
            var user = m.User;
            var e = db.EmployeeSet.Where(x => x.Account == user && x.Status == active).ToList().FirstOrDefault();
            if (e != null) list.Add((m, e));
        }
        if (t.DailySummaryPrivateEmail)
            foreach (var e in db.EmployeeSet.Where(x => x.Account == null && x.Status == active).ToList()
                         .Where(x => Scope.OwnsPerson(t, x, null)))
                list.Add((null, e));
        return list;
    }

    static DateTime? LastSent(TenantMembership m, Employee e) => m != null ? m.DailySummarySentAt : e.DailySummarySentAt;

    public static void StartFrom(AppDatabase db, Tenant t, DateTime now)
    {
        if (t == null) return;
        var tid = t.Id;
        foreach (var m in db.TenantMembershipSet.Where(m => m.Tenant.Id == tid).ToList()) m.DailySummarySentAt = now;
        foreach (var e in db.EmployeeSet.Where(x => x.Account == null).ToList().Where(x => Scope.OwnsPerson(t, x, null)))
            e.DailySummarySentAt = now;
        App.Log.Info($"[Summary] {t.Code}: the daily summary switched on - it starts from {now:d. M. yyyy H:mm}.");
    }

    public static string RunTenant(AppDatabase db, Tenant t, DateTime now, bool force, List<Digest> sample = null)
    {
        if (t == null) return "";
        if (!t.DailySummary) return $"{t.Code}: the daily summary is off.";
        if (!force)
        {
            t.DailySummaryRunOn = now;
            db.SaveChanges();
        }
        var mailer = Util.SmtpMailer.OrWarn(t, "Daily summary");
        if (mailer == null) return $"{t.Code}: mail is not set up (Settings › Modules › Mail) - nothing sent.";
        var sent = new List<string>(); var same = 0; var off = 0; var none = 0; var failed = new List<string>();
        foreach (var (m, e) in People(db, t))
        {
            if (e.DailySummaryOff) { off++; continue; }
            var to = EmailOf(e, t);
            if (to == "" || !HasOpenWork(db, t, e)) { none++; continue; }
            var d = Build(db, t, e, Since(LastSent(m, e), now), now);
            if (!d.Changed) { same++; continue; }
            try
            {
                var html = Html(d);
                mailer.SendHtmlEmail(to, Subject(d), html);
                foreach (var w in d.CoOwnerTasks) WorkItems.MarkCoOwnerTold(w, e.Id);
                if (m != null) m.DailySummarySentAt = now; else e.DailySummarySentAt = now;
                db.SaveChanges();
                sent.Add(e.Name);
                sample?.Add(d);
            }
            catch (Exception ex)
            {
                failed.Add(e.Name);
                App.Log.Warning($"[Summary] {t.Code} {e.Name}: not sent - {ex.Message} {ex.InnerException?.Message}");
            }
        }
        var text = (            $"{t.Code}: sent to {sent.Count} ({string.Join(", ", sent)}); nothing new for {same}; opted out {off}; without open work or e-mail {none}" + (failed.Count > 0 ? $"; failed {string.Join(", ", failed)}" : "") + ".");
        App.Log.Info("[Summary] " + text);
        return text;
    }

    public static string RunAll(AppDatabase db, DateTime now)
    {
        var parts = new List<string>();
        foreach (var t in db.TenantSet.Where(x => x.DailySummary && x.Active).ToList())
        {
            if (!Due(HourOf(t), t.DailySummaryRunOn, now)) continue;
            try { parts.Add(RunTenant(db, t, now, false)); }
            catch (Exception ex) { App.Log.Warning($"[Summary] {t.Code}: {ex.Message}"); }
        }
        return parts.Count == 0 ? "No daily summary due." : string.Join(" ", parts);
    }

    public static string SummaryRow(Tenant t)
    {
        if (t == null) return "";
        return t.DailySummary
            ? $"● Daily summary by e-mail – to everyone with tasks, every day after {HourOf(t)}:00 (what changed since their last summary). On."
            : "○ Daily summary by e-mail – to everyone with tasks. Off.";
    }

    public static string PrivateEmailRow(Tenant t)
    {
        if (t == null) return "";
        return t.DailySummaryPrivateEmail
            ? "● People without a user account get the daily summary at their private e-mail. On."
            : "○ People without a user account get the daily summary at their private e-mail. Off: only to account e-mails.";
    }

    public static string TaskLinksRow(Tenant t)
    {
        if (t == null) return "";
        return t.DailySummaryTaskLinks
            ? "● Done/Note links in the daily summary – a person marks their task done or adds a note from the phone, without signing in (30 days). On."
            : "○ Done/Note links in the daily summary. Off: the summary links only to Makej (sign-in needed).";
    }

    public static string AutoStatusRow(Tenant t)
    {
        if (t == null) return "";
        return t.AutoSendStatus
            ? "● Weekly status and summary sent automatically – to the recipients in the project's report settings, without review, in the projects that say so there. On."
            : "○ Weekly status and summary sent automatically – to the recipients in the project's report settings. Off: the leader reviews and sends them.";
    }

    public static string SendNow(AppDatabase db, IBusinessContext ctx)
    {
        if (!Access.IsManager(db, ctx)) throw new BusinessException(App.Translations.SummaryManagersOnly);
        var t = TenantContext.Current(db, ctx);
        if (t == null) throw new BusinessException("Choose a tenant.");
        if (!t.DailySummary) throw new BusinessException(App.Translations.SummaryOffFirst);
        Util.SmtpMailer.Require(t);
        return RunTenant(db, t, DateTime.Now, true);
    }
}
