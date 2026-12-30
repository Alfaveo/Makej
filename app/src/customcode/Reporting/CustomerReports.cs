namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public enum CustomerReport { DailyActivity, OpenProjects }

public static class CustomerReports
{

    public static bool Switch(Tenant tenant, CustomerReport report) =>
        tenant != null && (report == CustomerReport.DailyActivity ? tenant.ReportDailyActivity : tenant.ReportOpenProjects);

    public static bool On(Tenant tenant, CustomerReport report) =>
        TenantModules.On(tenant, TenantModule.Reports) && Switch(tenant, report)
        && (report != CustomerReport.DailyActivity || TenantModules.On(tenant, TenantModule.Time));

    public static string SenderName(Tenant tenant)
    {
        var n = (tenant?.MailFromName ?? "").Trim();
        return n != "" ? n : (tenant?.Name ?? "Makej").Trim();
    }

    public static bool NoDescription(string name)
    {
        var n = (name ?? "").Trim();
        return n == "" || string.Equals(n, "NA", StringComparison.OrdinalIgnoreCase) || string.Equals(n, "N/A", StringComparison.OrdinalIgnoreCase);
    }

    public static string Hours(decimal hours, bool czech) =>
        hours.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public class RunResult
    {
        public int Sent;
        public int Failed;
        public int Skipped;
        public List<string> Lines = new List<string>();
        public override string ToString() => $"sent {Sent}, failed {Failed}, skipped {Skipped}";
    }

    public class DailyRow
    {
        public string Project { get; set; }
        public string Description { get; set; }
        public bool WithoutDescription { get; set; }
        public decimal Hours { get; set; }
        public string Employee { get; set; }
    }

    public class DailyModel
    {
        public bool Czech { get; set; }
        public string Sender { get; set; }
        public string Customer { get; set; }
        public DateTime Day { get; set; }
        public List<DailyRow> Rows { get; set; } = new List<DailyRow>();
        public decimal TotalHours => Rows.Sum(r => r.Hours);
        public string H(decimal hours) => Hours(hours, Czech);
        public string DayText => Lang.Date(Czech, Day);
        public string Title => "Daily Activity Report";
        public string TotalLabel => "Total";
        public string ColActivity => "Activity";
        public string ColProject => "Project";
        public string ColHours => "Hours";
        public string ColEmployee => "Employee";
        public string NoDescriptionText => "(no description)";
        public string Footer => $"{Sender} sends you this summary every day work was done on your projects. Let us know if you no longer want to receive it.";
    }

    public static List<DailyRow> DailyRows(IEnumerable<Activity> activities)
    {
        var list = activities.ToList();
        var rows = list.Where(a => !NoDescription(a.Name)).OrderBy(a => a.DateStart)
            .Select(a => new DailyRow { Project = a.Case?.Name ?? "-", Description = a.Name.Trim(), Hours = a.Hours, Employee = a.Employee?.Name ?? "-" })
            .ToList();
        rows.AddRange(list.Where(a => NoDescription(a.Name))
            .GroupBy(a => new { Project = a.Case?.Name ?? "-", Employee = a.Employee?.Name ?? "-" })
            .Select(g => new DailyRow { Project = g.Key.Project, Employee = g.Key.Employee, WithoutDescription = true, Hours = g.Sum(a => a.Hours) }));

        return rows.Select((r, i) => (r, i)).OrderBy(x => x.r.Project).ThenBy(x => x.r.Employee).ThenBy(x => x.r.WithoutDescription).ThenBy(x => x.i)
            .Select(x => x.r).ToList();
    }

    public static RunResult SendDailyActivity(AppDatabase db, Tenant only, DateTime day) => SendManagementSummary(db, only, day);

    static RunResult SendCustomerDailyActivity(AppDatabase db, Tenant only, DateTime day)
    {
        var result = new RunResult();
        var from = day.Date;
        var to = from.AddDays(1);
        var customers = db.CompanySet.Where(c => db.ContactSet.Any(x => x.Company == c && x.DailyActivityReport == true)).ToList();
        var mailers = new Dictionary<Guid, Util.SmtpMailer>();
        foreach (var customer in customers)
        {
            var tenant = Scope.TenantOf(db, customer);
            if (only != null && (tenant == null || tenant.Id != only.Id)) continue;
            if (!On(tenant, CustomerReport.DailyActivity)) continue;
            var activities = db.ActivitySet.Where(x => x.Company == customer && x.DateStart >= from && x.DateStart < to).ToList();
            if (activities.Count == 0) continue;
            var contacts = db.ContactSet.Where(x => x.Company == customer && x.DailyActivityReport == true).ToList()
                .Where(x => (x.Email ?? "").Contains('@')).ToList();
            var recipients = contacts.Select(x => x.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (recipients.Count == 0)
            {
                result.Skipped++;
                result.Lines.Add($"{customer.Name}: no contact with an e-mail");
                continue;
            }
            if (!mailers.TryGetValue(tenant.Id, out var mailer))
                mailers[tenant.Id] = mailer = Util.SmtpMailer.OrWarn(tenant, "Daily activity report");
            if (mailer == null)
            {
                result.Skipped++;
                result.Lines.Add($"{customer.Name}: mail is not set up for {tenant.Code}");
                continue;
            }
            var model = new DailyModel
            {
                Czech = customer.Language != Language.ENGLISH,
                Sender = SenderName(tenant),
                Customer = customer.Name,
                Day = from,
                Rows = DailyRows(activities),
            };
            var subject = $"{model.Sender} Daily Report - {customer.Name} - {model.DayText}";
            var html = AppTemplates.DailyActivityReport.Render(model);
            if (Send(db, tenant, mailer, recipients, subject, html, contacts.FirstOrDefault(), result))
                result.Lines.Add($"{customer.Name}: {string.Join(", ", recipients)} ({model.TotalHours:0.##} h)");
        }
        App.Log.Info($"[Reports] Daily activity report {from:yyyy-MM-dd}{(only != null ? " for " + only.Code : "")}: {result}.");
        return result;
    }

    public class SummaryRow
    {
        public string Person = "", Customer = "", Project = "";
        public decimal Today, Total;
    }

    public class SummaryActivity
    {
        public string Person = "", Project = "", Span = "", Description = "";
        public decimal Hours;
    }

    public static List<SummaryRow> SummaryRows(List<Activity> today, Dictionary<Guid, decimal> totals) =>
        today.GroupBy(a => new { Person = a.Employee?.Name ?? "-", CaseId = a.Case?.Id })
            .Select(g =>
            {
                var c = g.First().Case;
                return new SummaryRow
                {
                    Person = g.Key.Person,
                    Customer = c?.Company?.Name ?? c?.Product?.Company?.Name ?? g.First().Company?.Name ?? "",
                    Project = c?.Name ?? "-",
                    Today = g.Sum(a => a.Hours),
                    Total = c != null && totals.TryGetValue(c.Id, out var t) ? t : g.Sum(a => a.Hours),
                };
            })
            .OrderBy(r => r.Person).ThenByDescending(r => r.Today).ThenBy(r => r.Project).ToList();

    public static List<string> ManagerEmails(AppDatabase db, Tenant tenant)
    {
        var active = EmployeeStatus.ACTIVE;
        var people = Scope.PeopleOf(db, tenant, db.EmployeeSet.Where(e => e.Status == active && e.Account != null).ToList());
        return CapacityWatch.Managers(db, tenant, people).Select(e => DailySummaryMail.EmailOf(e, tenant))
            .Where(x => x.Contains('@')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static RunResult SendManagementSummary(AppDatabase db, Tenant only, DateTime day)
    {
        var result = new RunResult();
        var from = day.Date;
        var to = from.AddDays(1);
        var running = ActivityStatus.START;
        var tenants = only != null ? new List<Tenant> { only } : db.TenantSet.Where(t => t.Active).ToList();
        foreach (var tenant in tenants)
        {
            if (!On(tenant, CustomerReport.DailyActivity)) continue;
            var tid = tenant.Id;
            var today = db.ActivitySet.Where(a => a.DateStart >= from && a.DateStart < to && a.ActivityStatus != running
                && a.Tenant.Id == tid).ToList();
            if (today.Count == 0)
            {
                result.Lines.Add($"{tenant.Code}: no time logged");
                continue;
            }
            var ids = today.Where(a => a.Case != null).Select(a => a.Case.Id).Distinct().ToList();
            var totals = db.ActivitySet.Where(a => a.Case != null && ids.Contains(a.Case.Id) && a.DateStart < to && a.ActivityStatus != running)
                .Select(a => new { CaseId = a.Case.Id, a.Hours }).ToList().GroupBy(x => x.CaseId).ToDictionary(g => g.Key, g => g.Sum(x => x.Hours));
            var recipients = ManagerEmails(db, tenant);
            if (recipients.Count == 0)
            {
                result.Skipped++;
                result.Lines.Add($"{tenant.Code}: no manager with an e-mail");
                continue;
            }
            var mailer = Util.SmtpMailer.OrWarn(tenant, "Daily summary of time");
            if (mailer == null)
            {
                result.Skipped++;
                result.Lines.Add($"{tenant.Code}: mail is not set up");
                continue;
            }
            var cs = Lang.CsOf(tenant);
            var sender = SenderName(tenant);
            var subject = $"{sender} Daily time summary - {Lang.Date(false, from)}";
            var html = AppTemplates.MasterTemplate.Render(SummaryHtml(cs, sender, from, today, SummaryRows(today, totals)));
            if (Send(db, tenant, mailer, recipients, subject, html, null, result))
                result.Lines.Add($"{tenant.Code}: {string.Join(", ", recipients)} ({today.Sum(a => a.Hours):0.##} h)");
        }
        App.Log.Info($"[Reports] Daily time summary {from:yyyy-MM-dd}{(only != null ? " for " + only.Code : "")}: {result}.");
        return result;
    }

    public static string SummaryHtml(bool cs, string sender, DateTime day, List<Activity> today, List<SummaryRow> rows)
    {
        string E(string x) => System.Net.WebUtility.HtmlEncode(x ?? "");
        string H(decimal h) => Hours(h, cs);

        const string th = "style=\"text-align:left;padding:4px 8px;border-bottom:1px solid #ccc\"";
        const string td = "style=\"padding:4px 8px;border-bottom:1px solid #eee\"";
        const string tdr = "style=\"padding:4px 8px;border-bottom:1px solid #eee;text-align:right;white-space:nowrap\"";
        var sb = new System.Text.StringBuilder("<div style=\"font-family:sans-serif;font-size:14px\">");
        var people = rows.Select(r => r.Person).Distinct().Count();
        var projects = today.Where(a => a.Case != null).Select(a => a.Case.Id).Distinct().Count();
        sb.Append($"<h2 style=\"font-size:18px\">{E("Daily time summary")} – {E(Lang.Date(cs, day))}</h2>");
        sb.Append($"<p>{E($"Total {H(today.Sum(a => a.Hours))} h · {people} people · {projects} projects")}</p>");

        sb.Append($"<h3 style=\"font-size:15px\">{E("Who worked on what (today / total on the project)")}</h3>");
        sb.Append($"<table style=\"border-collapse:collapse\"><tr><th {th}>{E("Person")}</th><th {th}>{E("Customer")}</th><th {th}>{E("Project")}</th>"
            + $"<th {th}>{E("Today (h)")}</th><th {th}>{E("Total (h)")}</th></tr>");
        foreach (var g in rows.GroupBy(r => r.Person))
        {
            var first = true;
            foreach (var r in g)
            {
                sb.Append($"<tr><td {td}>{(first ? "<b>" + E(r.Person) + "</b>" : "")}</td><td {td}>{E(r.Customer)}</td><td {td}>{E(r.Project)}</td>"
                    + $"<td {tdr}>{H(r.Today)}</td><td {tdr}>{H(r.Total)}</td></tr>");
                first = false;
            }
            if (g.Count() > 1)
                sb.Append($"<tr><td {td}></td><td {td}></td><td {td}><i>{E("Total of the day")}</i></td><td {tdr}><i>{H(g.Sum(r => r.Today))}</i></td><td {td}></td></tr>");
        }
        sb.Append("</table>");

        sb.Append($"<h3 style=\"font-size:15px\">{E("The day's activity")}</h3>");
        sb.Append($"<table style=\"border-collapse:collapse\"><tr><th {th}>{E("Person")}</th><th {th}>{E("Time")}</th><th {th}>{E("Project")}</th>"
            + $"<th {th}>{E("Activity")}</th><th {th}>{E("Hours")}</th></tr>");
        var described = today.Where(a => !NoDescription(a.Name)).OrderBy(a => a.Employee?.Name ?? "").ThenBy(a => a.DateStart).ToList();
        foreach (var a in described)
            sb.Append($"<tr><td {td}>{E(a.Employee?.Name ?? "-")}</td><td {td}>{a.DateStart:H:mm}–{a.DateStop:H:mm}</td><td {td}>{E(a.Case?.Name ?? "-")}</td>"
                + $"<td {td}>{E(a.Name.Trim())}</td><td {tdr}>{H(a.Hours)}</td></tr>");
        foreach (var g in today.Where(a => NoDescription(a.Name)).GroupBy(a => new { P = a.Employee?.Name ?? "-", C = a.Case?.Name ?? "-" }).OrderBy(g => g.Key.P))
            sb.Append($"<tr><td {td}>{E(g.Key.P)}</td><td {td}></td><td {td}>{E(g.Key.C)}</td><td {td}><i>{E("(no description)")}</i></td><td {tdr}>{H(g.Sum(a => a.Hours))}</td></tr>");
        sb.Append("</table>");
        sb.Append($"<p style=\"font-size:12px;color:#666\">{E($"{sender} sends this summary to the management every day time was logged.")}</p></div>");
        return sb.ToString();
    }

    public class OpenProjectsModel
    {
        public bool Czech { get; set; }
        public string Sender { get; set; }
        public string Owner { get; set; }
        public List<CaseReportDTO> Projects { get; set; } = new List<CaseReportDTO>();
        public string Title => "Open Projects Report";
        public string ColProject => "Project Name";
        public string ColCustomer => "Customer";
        public string ColEstimate => "Hours Estimation";
        public string ColSpent => "Hours Spent";
        public string ColStart => "Project Start";
        public string ColFinish => "Planned Finish";
        public string H(decimal hours) => Hours(hours, Czech);
        public string CountText => (Projects.Count + (Projects.Count == 1 ? " project" : " projects"));
    }

    public static RunResult SendOpenProjects(AppDatabase db, Tenant only)
    {
        var result = new RunResult();
        var openStatuses = new[] { CaseStatus.APPROVED_x, CaseStatus.OPEN };

        var rows = db.CaseSet
            .Where(x => openStatuses.Contains(x.Status) && x.Owner.Notifications)
            .ToList()
            .Select(CaseToReportDTOMapper.ToDto)
            .Where(r => !string.IsNullOrWhiteSpace(r.OwnerEmail))
            .ToList();
        var tenants = db.TenantSet.Where(t => t.Active).ToList().ToDictionary(t => t.Id);
        foreach (var group in rows.GroupBy(r => new { r.OwnerId, r.OwnerName, r.OwnerEmail, r.TenantId }))
        {
            var tenant = group.Key.TenantId.HasValue && tenants.TryGetValue(group.Key.TenantId.Value, out var t) ? t : null;
            if (tenant == null || (only != null && tenant.Id != only.Id)) continue;
            if (!On(tenant, CustomerReport.OpenProjects)) continue;
            var mailer = Util.SmtpMailer.OrWarn(tenant, "Open projects report for " + group.Key.OwnerName);
            if (mailer == null)
            {
                result.Skipped++;
                result.Lines.Add($"{group.Key.OwnerName}: mail is not set up for {tenant?.Code}");
                continue;
            }
            var model = new OpenProjectsModel
            {
                Czech = !(tenant.DefaultLanguage ?? "en").Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase),
                Sender = SenderName(tenant),
                Owner = group.Key.OwnerName,
                Projects = group.OrderBy(p => p.EstimatedFinish ?? DateTime.MaxValue).ThenBy(p => p.ProjectName).ToList(),
            };
            var subject = $"{model.Sender} Open Projects Report - {group.Key.OwnerName}";
            var html = AppTemplates.DailyProjectReport.Render(model);
            if (Send(db, tenant, mailer, new List<string> { group.Key.OwnerEmail.Trim() }, subject, html, null, result))
                result.Lines.Add($"{group.Key.OwnerName}: {group.Key.OwnerEmail} ({model.Projects.Count} projects)");
        }
        App.Log.Info($"[Reports] Open projects report{(only != null ? " for " + only.Code : "")}: {result}.");
        return result;
    }

    static bool Send(AppDatabase db, Tenant tenant, Util.SmtpMailer mailer, List<string> recipients, string subject, string html, Contact contact, RunResult result)
    {
        try
        {
            mailer.SendMassHtmlEmail(recipients, subject, html);
        }
        catch (Exception ex)
        {
            result.Failed++;
            result.Lines.Add($"{string.Join(", ", recipients)}: failed - {ex.Message}");
            App.Log.Error($"[Reports] {subject}: the mail to {string.Join(", ", recipients)} failed: {ex.Message}");
            return false;
        }
        result.Sent++;
        try
        {
            var tid = tenant?.Id;
            var mailbox = db.MailboxSet.FirstOrDefault(x => x.MailboxType == MailboxType.NOTIF && x.Tenant.Id == tid);
            if (mailbox != null)
                db.MailCommunicationSet.Add(new MailCommunication
                {
                    Mailbox = mailbox,
                    MailDirection = MailDirection.OUT,
                    TaskStatus = TaskStatus.DONE,
                    Subject = subject,
                    Message = html,
                    Sender = mailer.FromAddress,
                    To = string.Join("; ", recipients),
                    Contact = contact,
                    ReceivedAt = DateTime.Now,
                });
        }
        catch (Exception ex)
        {
            App.Log.Warning($"[Reports] {subject}: sent, but not written into the mail log: {ex.Message}");
        }
        return true;
    }

    public static bool CanSendNow(AppDatabase db, IBusinessContext ctx) =>
        TenantContext.Current(db, ctx) != null && Access.IsManager(db, ctx);

    public static string SendNow(AppDatabase db, IBusinessContext ctx, Tenant tenant, CustomerReport report)
    {
        if (tenant == null) throw new BusinessException("Choose a tenant.");
        if (!Access.IsManager(db, ctx) || !Scope.CanManage(db, ctx, tenant)) throw new BusinessException(App.Translations.ReportsNotAllowed);
        if (!On(tenant, report)) throw new BusinessException(App.Translations.ReportsOff);
        Util.SmtpMailer.Require(tenant);
        var r = report == CustomerReport.DailyActivity ? SendDailyActivity(db, tenant, DateTime.Today) : SendOpenProjects(db, tenant);
        var head = string.Format(App.Translations.ReportsSentNow, r.Sent, r.Failed, r.Skipped);
        return r.Lines.Count == 0 ? head + " " + App.Translations.ReportsNothingToSend : head + "\n" + string.Join("\n", r.Lines);
    }

    public static string StateOf(Tenant tenant, CustomerReport report) =>
        On(tenant, report) ? "● " + App.Translations.ReportsStateOn : "○ " + App.Translations.ReportsStateOff;
}
