namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

public class RecordsFileDto
{
    [YamlMember(Alias = "_kind", ApplyNamingConventions = false, Order = -3)]
    public string Kind { get; set; }
    [YamlMember(Alias = "_exportedAt", ApplyNamingConventions = false, Order = -2)]
    public DateTime? ExportedAt { get; set; }
    [YamlMember(Alias = "_tenant", ApplyNamingConventions = false, Order = -1)]
    public string Tenant { get; set; }
    public List<RecInvoiceDto> Invoices { get; set; }
    public List<RecMailDto> Mails { get; set; }
    public List<RecInboxDto> Inbox { get; set; }
    public List<RecRequestDto> Requests { get; set; }
    public List<RecMessageDto> Messages { get; set; }
    public List<RecActivityDto> Activities { get; set; }
    public List<RecMonthDto> Months { get; set; }
}

public class RecInvoiceDto
{
    public string Name { get; set; }

    public string Status { get; set; }
    public string InvoiceType { get; set; }
    public string PersonaType { get; set; }
    public string TaxCategory { get; set; }
    public string Currency { get; set; }

    public string Payer { get; set; }
    public string Person { get; set; }
    public DateTime? DateOfIssue { get; set; }
    public DateTime? DateOfSupply { get; set; }
    public DateTime? PaymentDueDate { get; set; }
    public DateTime? DateOfPayment { get; set; }
    public string PurchaseOrder { get; set; }
    public decimal? TotalWithoutVat { get; set; }
    public decimal? TotalVat { get; set; }
    public decimal? TotalWithVat { get; set; }
    public DateTime? CreatedAt { get; set; }

    public List<RecInvoiceLineDto> Lines { get; set; }
    public List<RecTaxLineDto> Taxes { get; set; }
}

public class RecInvoiceLineDto
{
    public string Name { get; set; }
    public decimal? Count { get; set; }
    public decimal? UnitAmount { get; set; }
    public decimal? Discount { get; set; }
    public string Unit { get; set; }
    public string Currency { get; set; }
    public string TaxType { get; set; }
    public string TaxCategory { get; set; }

    public string Project { get; set; }
    public decimal? TotalWithoutVat { get; set; }
    public decimal? TotalVat { get; set; }
    public decimal? TotalWithVat { get; set; }
}

public class RecTaxLineDto
{
    public string TaxType { get; set; }
    public string Name { get; set; }
    public decimal? TotalWithoutVat { get; set; }
    public decimal? TotalVat { get; set; }
    public decimal? TotalWithVat { get; set; }
}

public class RecMailDto
{
    public string Mailbox { get; set; }
    public string MessageId { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public string Subject { get; set; }
    public string Sender { get; set; }
    public string To { get; set; }
    public string Cc { get; set; }
    public string References { get; set; }

    public string Direction { get; set; }
    public string Status { get; set; }

    public string Contact { get; set; }
    public string Project { get; set; }
    public DateTime? CreatedAt { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Message { get; set; }
}

public class RecInboxDto
{

    public string Key { get; set; }

    public string Kind { get; set; }
    public string State { get; set; }
    public string Severity { get; set; }
    public string Priority { get; set; }
    public string Title { get; set; }
    public string Project { get; set; }
    public string Application { get; set; }
    public string Company { get; set; }
    public string Assignee { get; set; }
    public DateTime? Due { get; set; }
    public string Source { get; set; }
    public string Reason { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string ClosedBy { get; set; }

    public string Mail { get; set; }
    public string SenderEmail { get; set; }
    public string Subject { get; set; }
    public DateTime? CreatedAt { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Body { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Message { get; set; }
}

public class RecRequestDto
{
    public string Number { get; set; }
    public string Subject { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Text { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Summary { get; set; }
    public string SenderEmail { get; set; }
    public string SenderName { get; set; }

    public string Source { get; set; }
    public DateTime ReceivedAt { get; set; }

    public string Kind { get; set; }
    public string State { get; set; }
    public bool? Large { get; set; }

    public string Company { get; set; }
    public string Product { get; set; }
    public string Contact { get; set; }
    public string Project { get; set; }
    public string Owner { get; set; }
    public string Assignee { get; set; }
    public DateTime? Due { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string DraftReply { get; set; }
    public string Task { get; set; }
    public string Reason { get; set; }
}

public class RecMessageDto
{
    public string Project { get; set; }
    public DateTime CreatedAt { get; set; }

    public string Type { get; set; }
    public string Subject { get; set; }
    public string SentBy { get; set; }

    public string SentByPerson { get; set; }
    public string SentByContact { get; set; }
    public string Recipient { get; set; }

    public string CreatedBy { get; set; }
    public DateTime? MailedAt { get; set; }
    public string MailedTo { get; set; }
    public string ExternalId { get; set; }

    public string Task { get; set; }
    public string Item { get; set; }

    public string Request { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Body { get; set; }
}

public class RecActivityDto
{
    public string Project { get; set; }
    public string Person { get; set; }
    public DateTime Start { get; set; }
    public DateTime? Stop { get; set; }
    public string Name { get; set; }
    public decimal? Hours { get; set; }
    public long? Week { get; set; }

    public string Status { get; set; }
    public bool? Overtime { get; set; }
    public bool? Invoiced { get; set; }
    public decimal? CostRate { get; set; }
    public string CostCurrency { get; set; }

    public string ProjectStatus { get; set; }
    public string Company { get; set; }
    public string Application { get; set; }

    public string Task { get; set; }
    public string Item { get; set; }

    public string Invoice { get; set; }
    public long? InvoiceLine { get; set; }
    public DateTime? CreatedAt { get; set; }
}

public class RecMonthDto
{

    public string Period { get; set; }
    public bool? Locked { get; set; }
    public DateTime? LockedAt { get; set; }
    public string LockedBy { get; set; }
    public List<RecMonthConfirmationDto> Confirmations { get; set; }
    public List<RecMonthEventDto> Events { get; set; }
}

public class RecMonthConfirmationDto
{

    public string Person { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public string ConfirmedBy { get; set; }
    public decimal? Hours { get; set; }
    public long? Logs { get; set; }
}

public class RecMonthEventDto
{

    public DateTime At { get; set; }
    public bool Locked { get; set; }
    public string By { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Reason { get; set; }
}

public sealed class RecordTokens
{
    static readonly Regex IdRx = new Regex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|(?<![0-9a-fA-F])[0-9a-fA-F]{32}(?![0-9a-fA-F])");
    static readonly Regex TokenRx = new Regex("\\{(N\\|)?([a-z]+):([^{}]*)\\}");

    readonly Dictionary<Guid, string> names = new Dictionary<Guid, string>();
    readonly Dictionary<string, Guid> ids = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

    public void Add(Guid id, string kind, string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        var token = kind + ":" + name.Replace("{", "(").Replace("}", ")");
        if (!names.ContainsKey(id)) names[id] = token;
        if (!ids.ContainsKey(token)) ids[token] = id;
    }

    public string Out(string key) => string.IsNullOrEmpty(key) ? key : IdRx.Replace(key, m =>
    {
        if (!Guid.TryParse(m.Value, out var g) || !names.TryGetValue(g, out var token)) return m.Value;
        return "{" + (m.Value.Length == 32 ? "N|" : "") + token + "}";
    });

    public string In(string key) => string.IsNullOrEmpty(key) ? key : TokenRx.Replace(key, m =>
    {
        if (!ids.TryGetValue(m.Groups[2].Value + ":" + m.Groups[3].Value, out var g)) return m.Value;
        return m.Groups[1].Success ? g.ToString("N") : g.ToString();
    });

    public static RecordTokens Of(AppDatabase db, Tenant t)
    {
        var x = new RecordTokens();
        var projects = Scope.TenantProjects(db, t, db.CaseSet).ToList();
        var pids = new HashSet<Guid>(projects.Select(p => p.Id));
        foreach (var p in projects) x.Add(p.Id, "p", RecordsFile.ProjectKey(p));
        foreach (var a in Scope.TenantApplications(db, t, db.ProductSet).ToList()) x.Add(a.Id, "a", a.Name);
        foreach (var c in Scope.TenantCompanies(db, t, db.CompanySet).ToList()) x.Add(c.Id, "c", c.Name);
        foreach (var e in db.EmployeeSet.ToList()) x.Add(e.Id, "e", e.Name);
        foreach (var b in db.MailboxSet.ToList().Where(b => t == null || b.Tenant.Id == t.Id)) x.Add(b.Id, "mb", b.Name);
        foreach (var m in db.MailCommunicationSet.ToList().Where(m => m.Case == null || pids.Contains(m.Case.Id))) x.Add(m.Id, "m", RecordsFile.MailKey(m));
        foreach (var r in db.RiskSet.ToList().Where(r => r.Case != null && pids.Contains(r.Case.Id))) x.Add(r.Id, "r", RecordsFile.ProjectKey(r.Case) + "|" + r.Title);
        foreach (var m in db.MilestoneSet.ToList().Where(m => m.Case != null && pids.Contains(m.Case.Id))) x.Add(m.Id, "ms", RecordsFile.ProjectKey(m.Case) + "|" + m.Code);
        foreach (var d in db.CaseDocumentSet.ToList().Where(d => d.Case != null && pids.Contains(d.Case.Id))) x.Add(d.Id, "d", RecordsFile.ProjectKey(d.Case) + "|" + (YamlIo.Has(d.Number) ? d.Number : d.Name));

        foreach (var m in db.MeetingSet.ToList().Where(m => !MeetingCases.IsGeneral(m) ? MeetingCases.Of(m).Any(c => pids.Contains(c.Id)) : (t == null || m.Tenant.Id == t.Id)))
            x.Add(m.Id, "mt", (RecordsFile.ProjectKey(MeetingCases.First(m)) ?? "") + "|" + m.Name + "|" + string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-ddTHH:mm}", m.Date));
        var work = WorkItemKind.WORK;
        foreach (var w in db.WorkItemSet.Where(w => w.Kind == work && w.Case != null).ToList().Where(w => pids.Contains(w.Case.Id))) x.Add(w.Id, "w", RecordsFile.ProjectKey(w.Case) + "|" + PlanImport.TaskKey(w));
        return x;
    }
}

public static class RecordsFile
{
    public const string Kind = "makej-records";

    public const int MaxBytes = 100 * 1024 * 1024;

    static string Null(string s) => string.IsNullOrEmpty(s) ? null : s;
    static List<T> NullIfEmpty<T>(List<T> list) => list == null || list.Count == 0 ? null : list;
    static bool Near(DateTime a, DateTime b) => Math.Abs((a - b).TotalSeconds) < 1;
    static bool Near(DateTime? a, DateTime? b) => a.HasValue && b.HasValue && Near(a.Value, b.Value);
    static bool Mine(Tenant row, Tenant t) => t == null || row == null || row.Id == t.Id;

    public static string ProjectKey(Case c) => c == null ? null : (YamlIo.Has(c.Number) ? c.Number : c.Name);
    public static string ContactKey(Contact c) => c == null ? null : (YamlIo.Has(c.Email) ? c.Email : c.Name);
    public static string MailKey(MailCommunication m) =>
        (m.Mailbox?.Name ?? "") + "|" + (YamlIo.Has(m.MessageId) ? m.MessageId.Trim() : (m.ReceivedAt.HasValue ? m.ReceivedAt.Value.ToString("yyyy-MM-ddTHH:mm:ss") : "") + " " + (m.Subject ?? "").Trim());

    static string UserKey(BusinessUser u) => u == null ? null : (YamlIo.Has(u.Email) ? u.Email : u.Login);

    public static RecordsFileDto Build(AppDatabase db, Tenant t, DateTime now, bool closedProjects = true)
    {
        var tokens = RecordTokens.Of(db, t);
        var projects = Scope.TenantProjects(db, t, db.CaseSet).ToList().Where(p => closedProjects || !DataExport.IsClosed(p)).ToList();
        var pids = new HashSet<Guid>(projects.Select(p => p.Id));
        bool InTenant(Case c) => c != null && pids.Contains(c.Id);

        var invoices = db.InvoiceSet.ToList().Where(i => Mine(i.Tenant, t)).OrderBy(i => i.Name).ThenBy(i => i.CreatedDate).ToList();
        var lineNo = new Dictionary<Guid, (string Invoice, long Line)>();
        var invoiceDtos = new List<RecInvoiceDto>();
        foreach (var i in invoices)
        {
            var iid = i.Id;
            var lines = Lines(db, i);
            for (var k = 0; k < lines.Count; k++) lineNo[lines[k].Id] = (i.Name, k + 1);
            invoiceDtos.Add(new RecInvoiceDto
            {
                Name = i.Name, Status = i.InvoiceStatus?.Code, InvoiceType = i.InvoiceType?.Code, PersonaType = i.PersonaType?.Code, TaxCategory = i.TaxCategory?.Code,
                Currency = i.Currency?.Code, Payer = i.CompanyPay?.Name, Person = i.EmployeeGet?.Name, DateOfIssue = i.DateOfIssue, DateOfSupply = i.DateOfSupply,
                PaymentDueDate = i.PaymentDueDate, DateOfPayment = i.DateOfPayment, PurchaseOrder = Null(i.PurchaseOrder),
                TotalWithoutVat = i.TotalAmountWithoutVAT, TotalVat = i.TotalVAT, TotalWithVat = i.TotalAmountWithVAT, CreatedAt = i.CreatedDate,
                Lines = NullIfEmpty(lines.Select(x => new RecInvoiceLineDto
                {
                    Name = x.Name, Count = x.Count, UnitAmount = x.UnitAmount, Discount = x.Discount != 0 ? x.Discount : (decimal?)null, Unit = x.InvoiceUnit?.Code,
                    Currency = x.Currency?.Code, TaxType = x.TaxType?.Code, TaxCategory = x.TaxCategory?.Code, Project = ProjectKey(x.Case),
                    TotalWithoutVat = x.TotalAmountWithoutVAT, TotalVat = x.TotalVAT, TotalWithVat = x.TotalAmountWithVAT,
                }).ToList()),
                Taxes = NullIfEmpty(db.TaxItemSet.Where(x => x.Invoice.Id == iid).ToList().OrderBy(x => x.TaxType?.Code).Select(x => new RecTaxLineDto
                {
                    TaxType = x.TaxType?.Code, Name = Null(x.Name), TotalWithoutVat = x.TotalAmountWithoutVAT, TotalVat = x.TotalVAT, TotalWithVat = x.TotalAmountWithVAT,
                }).ToList()),
            });
        }

        var mails = db.MailCommunicationSet.ToList().Where(m => m.Case == null || InTenant(m.Case))
            .OrderBy(m => m.Mailbox?.Name).ThenBy(m => m.ReceivedAt).ThenBy(m => m.MessageId).ThenBy(m => m.CreatedDate).ToList();
        var work = WorkItemKind.WORK;
        var inbox = db.WorkItemSet.Where(w => w.Kind != work).ToList().Where(w => Mine(w.Tenant, t) && (w.Case == null || InTenant(w.Case)))
            .OrderBy(w => w.CreatedDate).ThenBy(w => w.Key).ThenBy(w => w.Title).ToList();
        var messages = db.CaseMessageSet.ToList().Where(m => InTenant(m.Case)).OrderBy(m => ProjectKey(m.Case)).ThenBy(m => m.CreatedAt).ToList();
        var activities = db.ActivitySet.ToList().Where(a => InTenant(a.Case)).OrderBy(a => a.DateStart).ThenBy(a => a.Employee?.Name).ThenBy(a => ProjectKey(a.Case)).ToList();

        var tid = t?.Id;
        var months = tid == null ? new List<TimeMonth>() : db.TimeMonthSet.Where(m => m.Tenant.Id == tid).ToList().OrderBy(m => m.Month).ToList();
        var mids = months.Select(m => m.Id).ToList();
        var confirmations = db.TimeMonthConfirmationSet.Where(c => mids.Contains(c.TimeMonth.Id)).ToList();
        var events = db.TimeMonthEventSet.Where(e => mids.Contains(e.TimeMonth.Id)).ToList();

        string Task(WorkItem w) => w != null && w.Kind == WorkItemKind.WORK ? PlanImport.TaskKey(w) : null;
        string Item(WorkItem w) => w != null && w.Kind != WorkItemKind.WORK ? tokens.Out(ItemKey(w)) : null;

        return new RecordsFileDto
        {
            Kind = Kind,
            ExportedAt = now,
            Tenant = t?.Code,
            Invoices = invoiceDtos,
            Mails = mails.Select(m => new RecMailDto
            {
                Mailbox = m.Mailbox?.Name, MessageId = Null(m.MessageId), ReceivedAt = m.ReceivedAt, Subject = m.Subject, Sender = Null(m.Sender), To = Null(m.To), Cc = Null(m.Cc),
                References = Null(m.References), Direction = m.MailDirection?.Code, Status = m.TaskStatus?.Code, Contact = ContactKey(m.Contact), Project = ProjectKey(m.Case),
                CreatedAt = m.CreatedDate, Message = Null(YamlIo.Text(m.Message)),
            }).ToList(),
            Inbox = inbox.Select(w => new RecInboxDto
            {
                Key = tokens.Out(Null(w.Key)), Kind = w.Kind?.Code, State = w.State?.Code, Severity = w.Severity?.Code, Priority = w.Priority == null || w.Priority == Priority.NONE ? null : w.Priority.Code,
                Title = w.Title, Project = ProjectKey(w.Case), Application = w.Product?.Name, Company = w.Company?.Name, Assignee = w.Assignee?.Name, Due = w.DueDate,
                Source = Null(w.Source), Reason = Null(YamlIo.Text(w.Reason)), ClosedAt = w.ClosedAt, ClosedBy = Null(w.ClosedBy), Mail = w.Mail == null ? null : MailKey(w.Mail),
                SenderEmail = Null(w.SenderEmail), Subject = Null(w.Subject), CreatedAt = w.CreatedDate, Body = Null(YamlIo.Text(w.Body)), Message = Null(YamlIo.Text(w.Message)),
            }).ToList(),
            Messages = messages.Select(m => new RecMessageDto
            {
                Project = ProjectKey(m.Case), CreatedAt = m.CreatedAt, Type = m.Type?.Code, Subject = Null(m.Subject), SentBy = Null(m.SentBy), SentByPerson = m.SentByEmployee?.Name,
                SentByContact = ContactKey(m.SentByCustomerContact), Recipient = ContactKey(m.Recipient), CreatedBy = UserKey(m.CreatedBy), MailedAt = m.MailedAt, MailedTo = Null(m.MailedTo),
                ExternalId = Null(m.ExternalId), Task = Task(m.WorkItem), Item = Item(m.WorkItem), Body = Null(YamlIo.Text(m.Body)),
            }).ToList(),
            Activities = activities.Select(a => new RecActivityDto
            {
                Project = ProjectKey(a.Case), Person = a.Employee?.Name, Start = a.DateStart, Stop = a.DateStop, Name = a.Name, Hours = a.Hours, Week = a.Week != 0 ? a.Week : (long?)null,
                Status = a.ActivityStatus?.Code, Overtime = a.Overtime ? true : (bool?)null, Invoiced = a.EmployeeInvoiced ? true : (bool?)null, CostRate = a.CostRate != 0 ? a.CostRate : (decimal?)null,
                CostCurrency = a.CostCurrency?.Code, ProjectStatus = a.ProjectStatus?.Code, Company = a.Company?.Name, Application = a.Product?.Name,
                Task = Task(a.WorkItem), Item = Item(a.WorkItem),
                Invoice = a.EmployeeInvoice?.Name, InvoiceLine = a.EmployeeInvoiceItem != null && lineNo.TryGetValue(a.EmployeeInvoiceItem.Id, out var ln) ? ln.Line : (long?)null,
                CreatedAt = a.CreatedDate,
            }).ToList(),
            Months = NullIfEmpty(months.Select(m => new RecMonthDto
            {
                Period = MonthClose.Period(m.Month), Locked = m.Locked, LockedAt = m.LockedAt, LockedBy = Null(m.LockedBy),
                Confirmations = NullIfEmpty(confirmations.Where(c => c.TimeMonth.Id == m.Id).OrderBy(c => c.Employee?.Name).ThenBy(c => c.ConfirmedAt).Select(c => new RecMonthConfirmationDto
                {
                    Person = c.Employee?.Name, ConfirmedAt = c.ConfirmedAt, ConfirmedBy = Null(c.ConfirmedBy), Hours = c.Hours, Logs = c.Logs,
                }).ToList()),
                Events = NullIfEmpty(events.Where(e => e.TimeMonth.Id == m.Id).OrderBy(e => e.At).ThenBy(e => e.Locked).Select(e => new RecMonthEventDto
                {
                    At = e.At, Locked = e.Locked, By = Null(e.By), Reason = Null(e.Reason),
                }).ToList()),
            }).ToList()),
        };
    }

    static List<InvoiceItem> Lines(AppDatabase db, Invoice i)
    {
        var iid = i.Id;
        return db.InvoiceItemSet.Where(x => x.Invoice.Id == iid).ToList().OrderBy(x => x.CreatedDate).ThenBy(x => x.Name).ThenBy(x => x.TotalAmountWithoutVAT).ToList();
    }

    static string ItemKey(WorkItem w) => YamlIo.Has(w.Key) ? w.Key : $"{w.Kind?.Code}|{w.Title}|{w.CreatedDate:yyyy-MM-ddTHH:mm:ss}";

    public static string Yaml(AppDatabase db, Tenant t, DateTime now, out RecordsFileDto dto, bool closedProjects = true)
    {
        dto = Build(db, t, now, closedProjects);
        return YamlIo.Serialize(dto, Header(dto, now, closedProjects));
    }

    public static string Summary(RecordsFileDto d) =>
        $"{d.Invoices?.Count ?? 0} invoice(s), {d.Mails?.Count ?? 0} mail(s), {d.Inbox?.Count ?? 0} Inbox item(s), {d.Messages?.Count ?? 0} project message(s), {d.Activities?.Count ?? 0} activity(ies), {d.Months?.Count ?? 0} month(s) of the month close";

    static IEnumerable<string> Header(RecordsFileDto d, DateTime now, bool closedProjects) => new[]
    {
        "Makej records export (Settings > Import & Export > 4 Records reads it back).",
        $"Exported {now:yyyy-MM-dd HH:mm} from the tenant {d.Tenant ?? "(none)"}: {Summary(d)}" + (closedProjects ? ", closed projects included." : ", open projects only (the records of closed projects are left out)."),
        "",
        "Import order on another instance: 1 settings, 2 data (with closed projects), 3 project management, 4 this file.",
        "How the import reads this file (it never deletes anything; a second import of the same file changes nothing):",
        "  - invoices match on their name, mails on mailbox + message id, Inbox items on their key (else kind + title +",
        "    created at), project messages on project + created at + type, activities on project + person + start,",
        "    months of the month close on the period (their confirmations on the person, their history on at + locked);",
        "  - months come after the activities (a locked month takes no new time log); an import never unlocks a month;",
        "  - references are names: projects (number, else name), people, companies, contacts (e-mail, else name);",
        "  - the ids inside an Inbox key travel as names ({p:NUMBER} = the project of that number);",
        "  - a missing field leaves the stored value alone; a state is written as it is (invoices through their workflow,",
        "    without its side effects; activities stopped or paid);",
        "  - nothing of the workflow runs for an imported record: no mail, no new ticket from a mail, no SLA timer, no",
        "    recalculation of the project's hours (the data file carries them).",
        "Not in this file: binary files (attachments of mails and messages, invoice PDFs, logos, knowledge bases, meeting",
        "recordings), AI call logs, API tokens (issue new ones on the new instance), the computed load of the plan.",
    };

    public sealed class Options { public string FileName = ""; public bool DryRun; }

    public static ImportReport Run(AppDatabase db, Tenant t, string yaml, Options o = null)
    {
        o ??= new Options();
        var r = new ImportReport { DryRun = o.DryRun, FileName = o.FileName ?? "" };
        var d = YamlIo.Parse<RecordsFileDto>(yaml, Kind, "Settings, data and project management have their own imports.", out var error, MaxBytes);
        if (d == null) { r.Refused = true; r.Errors.Add(error); return r; }
        if (t == null) { r.Refused = true; r.Errors.Add("you work in no tenant - choose one (Tenancy > Switch tenant) first"); return r; }
        var w = new Writer(db, t, r, o.DryRun);
        w.Validate(d);
        if (r.Errors.Count > 0) { r.Refused = true; return r; }
        WorkItems.Importing = true;
        try
        {
            w.Invoices(d.Invoices);
            w.Mails(d.Mails);
            w.Inbox(d.Inbox);
            w.Requests(d.Requests);
            w.Messages(d.Messages);
            w.Activities(d.Activities);

            w.Months(d.Months);
        }
        finally { WorkItems.Importing = false; }
        App.Log.Info($"Records import ({r.FileName}): " + r.Message("Records", SettingsImport.Label(t)));
        return r;
    }

    sealed class Writer
    {
        readonly AppDatabase db;
        readonly Tenant t;
        readonly ImportReport r;
        readonly bool dry;
        readonly List<Case> projects;
        readonly List<Product> applications;
        readonly List<Company> companies;
        readonly List<Contact> contacts;
        readonly List<Employee> people;
        readonly Dictionary<string, List<InvoiceItem>> lines = new Dictionary<string, List<InvoiceItem>>(StringComparer.OrdinalIgnoreCase);
        RecordTokens tokens;

        public Writer(AppDatabase db, Tenant t, ImportReport r, bool dry)
        {
            this.db = db; this.t = t; this.r = r; this.dry = dry;
            projects = Scope.TenantProjects(db, t, db.CaseSet).ToList();
            applications = Scope.TenantApplications(db, t, db.ProductSet).ToList();
            companies = Scope.TenantCompanies(db, t, db.CompanySet).ToList();
            var cids = new HashSet<Guid>(companies.Select(c => c.Id));
            contacts = db.ContactSet.Where(c => c.Company != null).ToList().Where(c => cids.Contains(c.Company.Id)).ToList();
            people = db.EmployeeSet.ToList();
        }

        Case Project(string key) => !YamlIo.Has(key) ? null
            : projects.FirstOrDefault(p => YamlIo.Has(p.Number) && YamlIo.Same(p.Number, key)) ?? projects.FirstOrDefault(p => YamlIo.Same(p.Name, key));
        Employee Person(string key) => !YamlIo.Has(key) ? null
            : people.FirstOrDefault(e => YamlIo.Same(e.Name, key)) ?? people.FirstOrDefault(e => YamlIo.Has(e.ShortName) && YamlIo.Same(e.ShortName, key));
        Company CompanyOf(string key) => !YamlIo.Has(key) ? null
            : companies.FirstOrDefault(c => YamlIo.Same(c.Name, key)) ?? db.CompanySet.Where(c => c.ServiceProvider).ToList().FirstOrDefault(c => YamlIo.Same(c.Name, key));
        Product Application(string key, Case p) => !YamlIo.Has(key) ? null
            : (p?.Product != null && YamlIo.Same(p.Product.Name, key) ? p.Product : applications.FirstOrDefault(a => YamlIo.Same(a.Name, key)));
        Contact ContactOf(string key, Company c = null)
        {
            if (!YamlIo.Has(key)) return null;
            var list = c == null ? contacts : contacts.Where(x => x.Company.Id == c.Id).ToList();
            return list.FirstOrDefault(x => YamlIo.Has(x.Email) && YamlIo.Same(x.Email, key)) ?? list.FirstOrDefault(x => YamlIo.Same(x.Name, key))
                ?? (c == null ? null : ContactOf(key));
        }
        WorkItem TaskOf(Case p, string key)
        {
            if (p == null || !YamlIo.Has(key)) return null;
            var pid = p.Id; var work = WorkItemKind.WORK; var k = key.Trim();
            var tasks = db.WorkItemSet.Where(w => w.Case.Id == pid && w.Kind == work).ToList();
            return tasks.FirstOrDefault(w => YamlIo.Same(w.Code, k)) ?? tasks.FirstOrDefault(w => !YamlIo.Has(w.Code) && YamlIo.Same(w.Name, k));
        }
        WorkItem ItemOf(string fileKey)
        {
            if (!YamlIo.Has(fileKey)) return null;
            var key = (tokens ??= RecordTokens.Of(db, t)).In(fileKey);
            var work = WorkItemKind.WORK;
            var byKey = db.WorkItemSet.Where(w => w.Key == key && w.Kind != work).ToList().OrderBy(w => w.CreatedDate).FirstOrDefault();
            if (byKey != null) return byKey;
            return db.WorkItemSet.Where(w => w.Kind != work && w.Key == "").ToList().FirstOrDefault(w => ItemKey(w) == key);
        }
        MailCommunication MailOf(string key)
        {
            if (!YamlIo.Has(key)) return null;
            var i = key.IndexOf('|');
            var box = i < 0 ? "" : key.Substring(0, i);
            var rest = i < 0 ? key : key.Substring(i + 1);
            var rows = db.MailCommunicationSet.Where(m => m.MessageId == rest).ToList();
            if (rows.Count == 0) rows = db.MailCommunicationSet.Where(m => m.Mailbox.Name == box).ToList().Where(m => MailKey(m) == key).ToList();
            return rows.FirstOrDefault(m => m.Mailbox != null && YamlIo.Same(m.Mailbox.Name, box)) ?? rows.FirstOrDefault();
        }
        static BusinessUser UserOf(string key) => !YamlIo.Has(key) ? null
            : App.Security.Users.ToList().FirstOrDefault(u => YamlIo.Same(u.Email, key) || YamlIo.Same(u.Login, key));

        T Code<T>(string section, string what, string code) where T : class, ICodebookEntry<T>
        {
            if (!YamlIo.Has(code)) return null;
            var v = YamlIo.Code<T>(code);
            if (v == null) r.Warnings.Add($"{section} {what}: unknown {typeof(T).Name} '{code}' - left alone");
            return v;
        }

        public void Validate(RecordsFileDto d)
        {
            var mailboxes = db.MailboxSet.ToList();
            foreach (var x in d.Invoices ?? new List<RecInvoiceDto>())
            {
                if (!YamlIo.Has(x.Name)) r.Errors.Add("an invoice without a name");
                else if (CompanyOf(x.Payer) == null) r.Errors.Add($"invoice {x.Name}: payer '{x.Payer}' not found - import the settings and data first");
            }
            foreach (var x in d.Mails ?? new List<RecMailDto>())
                if (!mailboxes.Any(b => YamlIo.Same(b.Name, x.Mailbox))) r.Errors.Add($"mail '{x.Subject}': mailbox '{x.Mailbox}' not found - import the settings first");

            foreach (var x in d.Messages ?? new List<RecMessageDto>())
                if (Project(x.Project) == null && !(YamlIo.Has(x.Request) && !YamlIo.Has(x.Project))) r.Errors.Add($"message of {x.CreatedAt:yyyy-MM-dd HH:mm}: project '{x.Project}' not found - import the data (closed projects too) first");
            foreach (var x in d.Activities ?? new List<RecActivityDto>())
            {
                if (Project(x.Project) == null) r.Errors.Add($"activity of {x.Start:yyyy-MM-dd HH:mm}: project '{x.Project}' not found - import the data (closed projects too) first");
                if (Person(x.Person) == null) r.Errors.Add($"activity of {x.Start:yyyy-MM-dd HH:mm}: person '{x.Person}' not found - import the settings first");
            }
            foreach (var x in d.Inbox ?? new List<RecInboxDto>())
                if (YamlIo.Code<WorkItemKind>(x.Kind) == null || x.Kind == WorkItemKind.WORK.Code) r.Errors.Add($"Inbox item '{x.Title}': unknown kind '{x.Kind}'");
            foreach (var x in d.Months ?? new List<RecMonthDto>())
            {
                if (!MonthOfPeriod(x.Period).HasValue) r.Errors.Add($"month '{x.Period}': not a month (yyyy-MM)");
                foreach (var c in x.Confirmations ?? new List<RecMonthConfirmationDto>())
                    if (Person(c.Person) == null) r.Errors.Add($"month {x.Period}: confirmation of '{c.Person}' - person not found - import the settings first");
            }
            if ((d.Months?.Count ?? 0) > 0 && t == null) r.Errors.Add("months of the month close belong to a tenant - choose one first");
        }

        static List<InvoiceStatus> PathTo(InvoiceStatus s)
        {
            if (s == null || s == InvoiceStatus.NEW) return new List<InvoiceStatus>();
            if (s == InvoiceStatus.ISSUED) return new List<InvoiceStatus> { InvoiceStatus.ISSUED };
            if (s == InvoiceStatus.PAID) return new List<InvoiceStatus> { InvoiceStatus.ISSUED, InvoiceStatus.PAID };
            if (s == InvoiceStatus.OVERDUE) return new List<InvoiceStatus> { InvoiceStatus.ISSUED, InvoiceStatus.OVERDUE };
            return new List<InvoiceStatus> { s };
        }

        public void Invoices(List<RecInvoiceDto> list)
        {
            if (list == null) return;
            var existing = db.InvoiceSet.ToList().Where(i => Mine(i.Tenant, t)).ToList();
            foreach (var x in list)
            {
                r.Of("invoices").InFile++;
                var person = Person(x.Person);
                var row = existing.Where(i => YamlIo.Same(i.Name, x.Name)).OrderBy(i => (x.Person != null && i.EmployeeGet?.Name == x.Person) ? 0 : 1).FirstOrDefault();
                r.Count("invoices", row == null);
                if (dry) { r.Of("invoice lines").InFile += x.Lines?.Count ?? 0; continue; }
                var created = row == null;
                if (created)
                {
                    row = db.InvoiceSet.Add(new Invoice
                    {
                        Tenant = t, Name = x.Name.Trim(), CompanyPay = CompanyOf(x.Payer), EmployeeGet = person, PurchaseOrder = x.PurchaseOrder ?? "",
                        Currency = YamlIo.Code<Currency>(x.Currency) ?? Currency.CZK, InvoiceStatus = InvoiceStatus.NEW,
                        InvoiceType = YamlIo.Code<InvoiceType>(x.InvoiceType) ?? InvoiceType.EXPENSE, PersonaType = YamlIo.Code<PersonaType>(x.PersonaType) ?? PersonaType.CONTRACTORS,
                        TaxCategory = YamlIo.Code<TaxCategory>(x.TaxCategory) ?? TaxCategory.EXEMPT_FROM_TAX,
                        DateOfIssue = x.DateOfIssue ?? DateTime.Today, DateOfSupply = x.DateOfSupply ?? x.DateOfIssue ?? DateTime.Today, PaymentDueDate = x.PaymentDueDate ?? x.DateOfIssue ?? DateTime.Today,
                        InvoiceItems = new List<InvoiceItem>(), TaxItems = new List<TaxItem>(),
                    });
                    existing.Add(row);
                    db.SaveChanges();
                    var target = YamlIo.Code<InvoiceStatus>(x.Status);
                    foreach (var step in PathTo(target))
                    {
                        try { SystemState.Mark(row).InvoiceStatus = step; db.SaveChanges(); }
                        catch (Exception ex) { r.Warnings.Add($"invoice {x.Name}: state {step.Code} refused - {ex.Message}"); break; }
                    }
                }
                else if (YamlIo.Has(x.Status) && row.InvoiceStatus?.Code != x.Status)
                    r.Warnings.Add($"invoice {x.Name}: state {row.InvoiceStatus?.Code} in the database, {x.Status} in the file - left (a state change runs the workflow)");
                if (x.Payer != null) row.CompanyPay = CompanyOf(x.Payer) ?? row.CompanyPay;
                if (x.Person != null) row.EmployeeGet = person ?? row.EmployeeGet;
                if (YamlIo.Has(x.Currency)) row.Currency = Code<Currency>("invoice", x.Name, x.Currency) ?? row.Currency;
                if (YamlIo.Has(x.InvoiceType)) row.InvoiceType = Code<InvoiceType>("invoice", x.Name, x.InvoiceType) ?? row.InvoiceType;
                if (YamlIo.Has(x.PersonaType)) row.PersonaType = Code<PersonaType>("invoice", x.Name, x.PersonaType) ?? row.PersonaType;
                if (YamlIo.Has(x.TaxCategory)) row.TaxCategory = Code<TaxCategory>("invoice", x.Name, x.TaxCategory) ?? row.TaxCategory;
                if (x.DateOfIssue.HasValue) row.DateOfIssue = x.DateOfIssue.Value;
                if (x.DateOfSupply.HasValue) row.DateOfSupply = x.DateOfSupply.Value;
                if (x.PaymentDueDate.HasValue) row.PaymentDueDate = x.PaymentDueDate.Value;
                if (x.DateOfPayment.HasValue || created) row.DateOfPayment = x.DateOfPayment;
                if (x.PurchaseOrder != null) row.PurchaseOrder = x.PurchaseOrder;
                db.SaveChanges();

                var mine = Lines(db, row);
                var used = new HashSet<Guid>();
                var ordered = new List<InvoiceItem>();
                foreach (var l in x.Lines ?? new List<RecInvoiceLineDto>())
                {
                    r.Of("invoice lines").InFile++;
                    var project = Project(l.Project);
                    var item = mine.FirstOrDefault(y => !used.Contains(y.Id) && YamlIo.Same(y.Name, l.Name) && (y.Case?.Id == project?.Id)
                        && (!l.TotalWithoutVat.HasValue || y.TotalAmountWithoutVAT == l.TotalWithoutVat.Value))
                        ?? mine.FirstOrDefault(y => !used.Contains(y.Id) && YamlIo.Same(y.Name, l.Name) && (y.Case?.Id == project?.Id));
                    r.Count("invoice lines", item == null);
                    if (item == null)
                    {
                        item = db.InvoiceItemSet.Add(new InvoiceItem
                        {
                            Invoice = row, Name = l.Name ?? "", Case = project, Count = l.Count ?? 0, UnitAmount = l.UnitAmount ?? 0, Discount = l.Discount ?? 0,
                            Currency = YamlIo.Code<Currency>(l.Currency) ?? row.Currency, InvoiceUnit = YamlIo.Code<InvoiceUnit>(l.Unit) ?? InvoiceUnit.HOUR,
                            TaxType = YamlIo.Code<TaxType>(l.TaxType) ?? TaxType.NON_VAT, TaxCategory = YamlIo.Code<TaxCategory>(l.TaxCategory) ?? row.TaxCategory,
                            TotalAmountWithoutVAT = l.TotalWithoutVat ?? 0, TotalVAT = l.TotalVat ?? 0, TotalAmountWithVAT = l.TotalWithVat ?? 0,
                        });
                        row.InvoiceItems.Add(item);
                        db.SaveChanges();
                    }
                    else
                    {

                        if (l.Count.HasValue && item.Count != l.Count.Value) item.Count = l.Count.Value;
                        if (l.UnitAmount.HasValue && item.UnitAmount != l.UnitAmount.Value) item.UnitAmount = l.UnitAmount.Value;
                        if (l.Discount.HasValue && item.Discount != l.Discount.Value) item.Discount = l.Discount.Value;
                        if (l.TotalWithoutVat.HasValue && item.TotalAmountWithoutVAT != l.TotalWithoutVat.Value) item.TotalAmountWithoutVAT = l.TotalWithoutVat.Value;
                        if (l.TotalVat.HasValue && item.TotalVAT != l.TotalVat.Value) item.TotalVAT = l.TotalVat.Value;
                        if (l.TotalWithVat.HasValue && item.TotalAmountWithVAT != l.TotalWithVat.Value) item.TotalAmountWithVAT = l.TotalWithVat.Value;
                    }
                    used.Add(item.Id);
                    ordered.Add(item);
                }
                lines[row.Name] = ordered;
                db.SaveChanges();

                if (x.TotalWithoutVat.HasValue) row.TotalAmountWithoutVAT = x.TotalWithoutVat.Value;
                if (x.TotalVat.HasValue) row.TotalVAT = x.TotalVat.Value;
                if (x.TotalWithVat.HasValue) row.TotalAmountWithVAT = x.TotalWithVat.Value;
                if (created && x.CreatedAt.HasValue) row.CreatedDate = x.CreatedAt.Value;
                db.SaveChanges();
            }
        }

        public void Mails(List<RecMailDto> list)
        {
            if (list == null) return;
            var mailboxes = db.MailboxSet.ToList();
            var created = new List<(MailCommunication Row, DateTime At)>();
            foreach (var x in list)
            {
                r.Of("mails").InFile++;
                var box = mailboxes.First(b => YamlIo.Same(b.Name, x.Mailbox));
                var bid = box.Id;
                var key = YamlIo.Has(x.MessageId) ? x.MessageId.Trim() : null;
                var row = key != null ? db.MailCommunicationSet.Where(m => m.Mailbox.Id == bid && m.MessageId == key).ToList().FirstOrDefault()
                    : db.MailCommunicationSet.Where(m => m.Mailbox.Id == bid).ToList().FirstOrDefault(m => !YamlIo.Has(m.MessageId) && Near(m.ReceivedAt, x.ReceivedAt) && YamlIo.Same(m.Subject, x.Subject));
                r.Count("mails", row == null);
                if (dry) continue;
                var project = Project(x.Project);
                if (row == null)
                {
                    row = db.MailCommunicationSet.Add(new MailCommunication
                    {
                        Mailbox = box, MessageId = key ?? "", Subject = x.Subject ?? "", Message = YamlIo.Text(x.Message) ?? "", Sender = x.Sender ?? "", To = x.To ?? "", Cc = x.Cc ?? "",
                        References = x.References ?? "", ReceivedAt = x.ReceivedAt, Case = project, Contact = ContactOf(x.Contact, project?.Company),
                        MailDirection = YamlIo.Code<MailDirection>(x.Direction) ?? MailDirection.IN, TaskStatus = YamlIo.Code<TaskStatus>(x.Status) ?? TaskStatus.NEW,
                    });

                    DataImport.MarkImported(row.Id);
                    if (x.CreatedAt.HasValue) created.Add((row, x.CreatedAt.Value));
                }
                if (x.Subject != null) row.Subject = x.Subject;
                if (x.Message != null) row.Message = YamlIo.Text(x.Message);
                if (x.Sender != null) row.Sender = x.Sender;
                if (x.To != null) row.To = x.To;
                if (x.Cc != null) row.Cc = x.Cc;
                if (x.References != null) row.References = x.References;
                if (x.ReceivedAt.HasValue) row.ReceivedAt = x.ReceivedAt;
                if (YamlIo.Has(x.Direction)) row.MailDirection = Code<MailDirection>("mail", x.Subject, x.Direction) ?? row.MailDirection;
                if (YamlIo.Has(x.Status)) row.TaskStatus = Code<TaskStatus>("mail", x.Subject, x.Status) ?? row.TaskStatus;
                if (YamlIo.Has(x.Project)) row.Case = project ?? row.Case;
                if (YamlIo.Has(x.Contact)) row.Contact = ContactOf(x.Contact, project?.Company) ?? row.Contact;
            }
            if (dry) return;
            db.SaveChanges();
            foreach (var (row, at) in created) row.CreatedDate = at;
            db.SaveChanges();
            tokens = null;
        }

        public void Inbox(List<RecInboxDto> list)
        {
            if (list == null) return;
            tokens = RecordTokens.Of(db, t);
            var work = WorkItemKind.WORK;
            var existing = db.WorkItemSet.Where(w => w.Kind != work).ToList().Where(w => Mine(w.Tenant, t)).ToList();
            var matched = new HashSet<Guid>();
            var created = new List<(WorkItem Row, DateTime At)>();
            var keys = list.Select(y => tokens.In(y.Key) ?? "").ToList();
            for (var n = 0; n < list.Count; n++)
            {
                var x = list[n];
                r.Of("inbox").InFile++;
                var kind = YamlIo.Code<WorkItemKind>(x.Kind);
                var key = keys[n];
                WorkItem row;
                if (key != "")
                {
                    var same = existing.Where(w => w.Key == key && !matched.Contains(w.Id)).ToList();

                    row = same.FirstOrDefault(w => Near(w.CreatedDate, x.CreatedAt))
                        ?? same.Where(w => !Enumerable.Range(0, list.Count).Any(k => k != n && keys[k] == key && Near(w.CreatedDate, list[k].CreatedAt)))
                            .OrderBy(w => w.State == WorkItemState.OPEN ? 0 : 1).FirstOrDefault();
                }
                else row = existing.FirstOrDefault(w => !matched.Contains(w.Id) && w.Key == "" && w.Kind == kind && YamlIo.Same(w.Title, x.Title) && Near(w.CreatedDate, x.CreatedAt));
                r.Count("inbox", row == null);
                if (dry) continue;
                if (row != null && x.CreatedAt.HasValue && !Near(row.CreatedDate, x.CreatedAt)) row.CreatedDate = x.CreatedAt.Value;
                var project = Project(x.Project);
                if (row == null)
                {
                    row = db.WorkItemSet.Add(new WorkItem
                    {
                        Key = key, Kind = kind, State = WorkItemState.OPEN, Title = x.Title ?? "", Name = "", Body = YamlIo.Text(x.Body) ?? "", Source = x.Source ?? WorkItemInbox.SourceSystem,
                        Case = project, Product = Application(x.Application, project) ?? project?.Product, Company = CompanyOf(x.Company) ?? project?.Company, Tenant = project?.Tenant ?? t,
                        Severity = YamlIo.Code<Severity>(x.Severity) ?? Severity.INFO, Priority = YamlIo.Code<Priority>(x.Priority) ?? Priority.NONE, WaitingKind = WaitingKind.NONE,
                        SenderEmail = x.SenderEmail ?? "", Subject = x.Subject ?? "", Message = YamlIo.Text(x.Message) ?? "", Reason = "", ClosedBy = "", Code = "",
                    });
                    existing.Add(row);
                    if (x.CreatedAt.HasValue) created.Add((row, x.CreatedAt.Value));
                }
                matched.Add(row.Id);
                if (YamlIo.Has(x.State)) row.State = Code<WorkItemState>("Inbox item", x.Title, x.State) ?? row.State;
                if (x.Title != null) row.Title = x.Title;
                if (x.Body != null) row.Body = YamlIo.Text(x.Body);
                if (YamlIo.Has(x.Severity)) row.Severity = Code<Severity>("Inbox item", x.Title, x.Severity) ?? row.Severity;
                if (YamlIo.Has(x.Priority)) row.Priority = Code<Priority>("Inbox item", x.Title, x.Priority) ?? row.Priority;
                if (YamlIo.Has(x.Assignee)) row.Assignee = Person(x.Assignee) ?? row.Assignee;
                if (x.Due.HasValue) row.DueDate = x.Due;
                if (YamlIo.Has(x.Source)) row.Source = x.Source;
                if (x.Reason != null) row.Reason = YamlIo.Text(x.Reason);
                if (x.ClosedAt.HasValue) row.ClosedAt = x.ClosedAt;
                if (x.ClosedBy != null) row.ClosedBy = x.ClosedBy;
                if (YamlIo.Has(x.Mail)) row.Mail = MailOf(x.Mail) ?? row.Mail;
                if (x.SenderEmail != null) row.SenderEmail = x.SenderEmail;
                if (x.Subject != null) row.Subject = x.Subject;
                if (x.Message != null) row.Message = YamlIo.Text(x.Message);
            }
            if (dry) return;
            db.SaveChanges();
            foreach (var (row, at) in created) row.CreatedDate = at;
            db.SaveChanges();
        }

        public void Messages(List<RecMessageDto> list)
        {
            if (list == null) return;
            foreach (var x in list)
            {
                r.Of("messages").InFile++;
                var project = Project(x.Project);

                var request = YamlIo.Has(x.Request) ? RequestOf(x.Request) : null;
                if (request != null && !AppNow.Platform.Packages.Makej.ai.Requests.IsConverted(request)) project = null;
                if (project == null && request == null) throw new BusinessException($"messages: no project {x.Project}.");
                var pid = project?.Id ?? Guid.Empty; var rid = request?.Id ?? Guid.Empty;
                var type = YamlIo.Code<MessageType>(x.Type);
                var at = x.CreatedAt;
                var row = (project != null ? db.CaseMessageSet.Where(m => m.Case.Id == pid) : db.CaseMessageSet.Where(m => m.Case == null && m.Request.Id == rid)).ToList()
                    .FirstOrDefault(m => Near(m.CreatedAt, at) && (type == null || m.Type == type));
                r.Count("messages", row == null);
                if (dry) continue;
                if (row == null)
                {
                    row = db.CaseMessageSet.Add(new CaseMessage
                    {
                        Case = project, CreatedAt = x.CreatedAt, Type = type, Subject = x.Subject ?? "", Body = YamlIo.Text(x.Body) ?? "", SentBy = x.SentBy ?? "",
                        MailedTo = x.MailedTo ?? "", ExternalId = x.ExternalId ?? "",
                    });

                    DataImport.MarkImported(row.Id);
                }
                if (x.Subject != null) row.Subject = x.Subject;
                if (x.Body != null) row.Body = YamlIo.Text(x.Body);
                if (x.SentBy != null) row.SentBy = x.SentBy;
                if (YamlIo.Has(x.SentByPerson)) row.SentByEmployee = Person(x.SentByPerson) ?? row.SentByEmployee;
                var company = project != null ? project.Company : request.Company;
                if (YamlIo.Has(x.SentByContact)) row.SentByCustomerContact = ContactOf(x.SentByContact, company) ?? row.SentByCustomerContact;
                if (YamlIo.Has(x.Recipient)) row.Recipient = ContactOf(x.Recipient, company) ?? row.Recipient;
                if (YamlIo.Has(x.CreatedBy)) row.CreatedBy = UserOf(x.CreatedBy) ?? row.CreatedBy;
                if (x.MailedAt.HasValue) row.MailedAt = x.MailedAt;
                if (x.MailedTo != null) row.MailedTo = x.MailedTo;
                if (x.ExternalId != null) row.ExternalId = x.ExternalId;
                if (project != null && YamlIo.Has(x.Task)) row.WorkItem = TaskOf(project, x.Task) ?? row.WorkItem;
                else if (project != null && YamlIo.Has(x.Item)) row.WorkItem = ItemOf(x.Item) ?? row.WorkItem;
                if (request != null) row.Request = request;
            }
            if (!dry) db.SaveChanges();
        }

        Request RequestOf(string number)
        {
            if (!YamlIo.Has(number)) return null;
            var n = number.Trim();
            return db.RequestSet.Local.FirstOrDefault(x => x.Number == n && Mine(x.Tenant, t))
                ?? Scope.TenantRequests(db, t, db.RequestSet).Where(x => x.Number == n).ToList().FirstOrDefault(x => Mine(x.Tenant, t));
        }

        public void Requests(List<RecRequestDto> list)
        {
            if (list == null) return;
            foreach (var x in list)
            {
                r.Of("requests").InFile++;
                var row = RequestOf(x.Number);
                r.Count("requests", row == null);
                if (dry) continue;
                var project = Project(x.Project);
                var company = CompanyOf(x.Company) ?? project?.Company;
                if (row == null)
                    row = db.RequestSet.Add(new Request
                    {
                        Tenant = t ?? company?.Tenant, Number = x.Number?.Trim() ?? "", ReceivedAt = x.ReceivedAt,
                        Subject = "", Text = "", Summary = "", SenderEmail = "", SenderName = "", Source = "", DraftReply = "", Reason = "", DecidedBy = "", ExternalRef = "", Proposed = "",
                    });
                if (x.Subject != null) row.Subject = x.Subject;
                if (x.Text != null) row.Text = YamlIo.Text(x.Text);
                if (x.Summary != null) row.Summary = YamlIo.Text(x.Summary);
                if (x.SenderEmail != null) row.SenderEmail = x.SenderEmail;
                if (x.SenderName != null) row.SenderName = x.SenderName;
                if (x.Source != null) row.Source = x.Source;
                row.ReceivedAt = x.ReceivedAt;
                if (YamlIo.Has(x.Kind)) row.Kind = YamlIo.Code<RequestKind>(x.Kind) ?? row.Kind;
                if (YamlIo.Has(x.State)) row.State = YamlIo.Code<RequestState>(x.State) ?? row.State;
                if (x.Large.HasValue) row.Large = x.Large.Value;
                row.Company = company ?? row.Company;
                if (YamlIo.Has(x.Product)) row.Product = Application(x.Product, project) ?? row.Product;
                if (YamlIo.Has(x.Contact)) row.Contact = ContactOf(x.Contact, company) ?? row.Contact;
                row.Case = project ?? row.Case;
                if (YamlIo.Has(x.Owner)) row.Owner = Person(x.Owner) ?? row.Owner;
                if (YamlIo.Has(x.Assignee)) row.Assignee = Person(x.Assignee) ?? row.Assignee;
                if (x.Due.HasValue) row.Due = x.Due.Value.Date;
                if (x.DraftReply != null) row.DraftReply = YamlIo.Text(x.DraftReply);
                if (x.Reason != null) row.Reason = x.Reason;
                if (YamlIo.Has(x.Task)) row.Task = TaskOf(project, x.Task) ?? row.Task;

                row.ProjectSource ??= AppNow.Platform.Packages.Makej.ai.Requests.SourceFor(db, row.Tenant ?? t, row.Source);

                row.Proposed = AppNow.Platform.Packages.Makej.ai.Requests.Snapshot(row);
            }
            if (!dry) db.SaveChanges();
        }

        public void Activities(List<RecActivityDto> list)
        {
            if (list == null) return;
            var invoices = db.InvoiceSet.ToList().Where(i => Mine(i.Tenant, t)).ToList();
            var created = new List<(Activity Row, DateTime At)>();
            var closing = new List<Activity>();
            int lockedLeft = 0, lockedSkipped = 0;
            foreach (var x in list)
            {
                r.Of("activities").InFile++;
                var project = Project(x.Project);
                var person = Person(x.Person);
                var pid = project.Id; var eid = person.Id; var start = x.Start;
                var row = db.ActivitySet.Where(a => a.Case.Id == pid && a.Employee.Id == eid).ToList().FirstOrDefault(a => Near(a.DateStart, start));

                if (row != null ? MonthClose.Locked(db, row) : MonthClose.LockedAt(db, project.Tenant ?? t, x.Start, x.Stop ?? x.Start))
                {
                    if (row != null) lockedLeft++; else lockedSkipped++;
                    continue;
                }
                r.Count("activities", row == null);
                if (dry) continue;
                var status = YamlIo.Code<ActivityStatus>(x.Status) ?? ActivityStatus.STOP;
                if (row == null)
                {
                    row = db.ActivitySet.Add(new Activity
                    {
                        Case = project, Employee = person, Company = CompanyOf(x.Company) ?? project.Company, Product = Application(x.Application, project) ?? project.Product,
                        Tenant = project.Tenant ?? t, Name = x.Name ?? "", DateStart = x.Start, DateStop = x.Stop ?? x.Start, Hours = x.Hours ?? 0,
                        ActivityStatus = status == ActivityStatus.START ? ActivityStatus.START : ActivityStatus.STOP,
                        ProjectStatus = YamlIo.Code<CaseStatus>(x.ProjectStatus) ?? project.Status, CostCurrency = YamlIo.Code<Currency>(x.CostCurrency) ?? Currency.CZK,
                    });

                    DataImport.MarkImported(row.Id);
                    if (x.CreatedAt.HasValue) created.Add((row, x.CreatedAt.Value));
                    if (status == ActivityStatus.CLOSE) closing.Add(row);
                }
                else if (YamlIo.Has(x.Status) && row.ActivityStatus != status)
                {
                    if (status == ActivityStatus.CLOSE && row.ActivityStatus == ActivityStatus.STOP) closing.Add(row);
                    else r.Warnings.Add($"activity {x.Person} {x.Start:yyyy-MM-dd HH:mm}: state {row.ActivityStatus?.Code} in the database, {x.Status} in the file - left");
                }
                if (x.Name != null) row.Name = x.Name;
                if (x.Stop.HasValue) row.DateStop = x.Stop.Value;
                if (x.Hours.HasValue && row.Hours != x.Hours.Value) { DataImport.MarkImported(row.Id); row.Hours = x.Hours.Value; }
                if (x.Week.HasValue) row.Week = x.Week.Value;
                if (x.Overtime.HasValue) row.Overtime = x.Overtime.Value;
                if (x.Invoiced.HasValue) row.EmployeeInvoiced = x.Invoiced.Value;
                if (x.CostRate.HasValue) row.CostRate = x.CostRate.Value;
                if (YamlIo.Has(x.CostCurrency)) row.CostCurrency = Code<Currency>("activity", x.Name, x.CostCurrency) ?? row.CostCurrency;
                if (YamlIo.Has(x.ProjectStatus)) row.ProjectStatus = Code<CaseStatus>("activity", x.Name, x.ProjectStatus) ?? row.ProjectStatus;
                if (YamlIo.Has(x.Company)) row.Company = CompanyOf(x.Company) ?? row.Company;
                if (YamlIo.Has(x.Application)) row.Product = Application(x.Application, project) ?? row.Product;
                if (YamlIo.Has(x.Task)) row.WorkItem = TaskOf(project, x.Task) ?? row.WorkItem;
                else if (YamlIo.Has(x.Item)) row.WorkItem = ItemOf(x.Item) ?? row.WorkItem;
                if (YamlIo.Has(x.Invoice))
                {
                    var inv = invoices.Where(i => YamlIo.Same(i.Name, x.Invoice)).ToList();
                    var invoice = inv.FirstOrDefault(i => i.EmployeeGet != null && i.EmployeeGet.Id == eid) ?? inv.FirstOrDefault();
                    if (invoice == null) r.Warnings.Add($"activity {x.Person} {x.Start:yyyy-MM-dd HH:mm}: invoice '{x.Invoice}' not found");
                    else
                    {
                        row.EmployeeInvoice = invoice;
                        if (x.InvoiceLine.HasValue && lines.TryGetValue(invoice.Name, out var ls) && x.InvoiceLine.Value >= 1 && x.InvoiceLine.Value <= ls.Count)
                            row.EmployeeInvoiceItem = ls[(int)x.InvoiceLine.Value - 1];
                    }
                }
            }
            if (lockedLeft > 0) r.Warnings.Add($"activities: {lockedLeft} in a locked month left as they are (month close)");
            if (lockedSkipped > 0) r.Warnings.Add($"activities: {lockedSkipped} new in a locked month not imported (month close; correct a locked month by an amendment)");
            if (dry) return;
            db.SaveChanges();
            foreach (var a in closing)
            {
                try { SystemState.Mark(a).ActivityStatus = ActivityStatus.CLOSE; db.SaveChanges(); }
                catch (Exception ex) { r.Warnings.Add($"activity {a.Employee?.Name} {a.DateStart:yyyy-MM-dd HH:mm}: state CLOSE refused - {ex.Message}"); }
            }
            foreach (var (row, at) in created) row.CreatedDate = at;
            db.SaveChanges();
        }

        public void Months(List<RecMonthDto> list)
        {
            if (list == null || t == null) return;
            var tid = t.Id;
            var existing = db.TimeMonthSet.Where(m => m.Tenant.Id == tid).ToList();
            int keptUnlocked = 0;
            foreach (var x in list)
            {
                r.Of("months").InFile++;
                var month = MonthOfPeriod(x.Period).Value;
                var row = existing.FirstOrDefault(m => m.Month.Date == month);
                r.Count("months", row == null);
                var mid = row?.Id;
                var confirmations = mid == null ? new List<TimeMonthConfirmation>() : db.TimeMonthConfirmationSet.Where(c => c.TimeMonth.Id == mid).ToList();
                var events = mid == null ? new List<TimeMonthEvent>() : db.TimeMonthEventSet.Where(e => e.TimeMonth.Id == mid).ToList();
                if (dry)
                {
                    foreach (var c in x.Confirmations ?? new List<RecMonthConfirmationDto>())
                    { r.Of("month confirmations").InFile++; var pid = Person(c.Person)?.Id; r.Count("month confirmations", !confirmations.Any(y => y.Employee != null && y.Employee.Id == pid)); }
                    foreach (var e in x.Events ?? new List<RecMonthEventDto>())
                    { r.Of("month history").InFile++; r.Count("month history", !events.Any(y => y.Locked == e.Locked && Near(y.At, e.At))); }
                    continue;
                }
                if (row == null)
                {
                    row = db.TimeMonthSet.Add(new TimeMonth { Tenant = t, Month = month, Period = MonthClose.Period(month), Locked = false, LockedBy = "" });
                    existing.Add(row);
                }

                var keep = x.Locked == false && row.Locked;
                if (keep) keptUnlocked++;
                else
                {
                    if (x.Locked == true) row.Locked = true;
                    if (x.LockedAt.HasValue) row.LockedAt = x.LockedAt;
                    if (x.LockedBy != null) row.LockedBy = x.LockedBy;
                }
                foreach (var c in x.Confirmations ?? new List<RecMonthConfirmationDto>())
                {
                    r.Of("month confirmations").InFile++;
                    var person = Person(c.Person);
                    var pid = person.Id;
                    var cr = confirmations.FirstOrDefault(y => y.Employee != null && y.Employee.Id == pid);
                    r.Count("month confirmations", cr == null);
                    if (cr == null)
                    {
                        cr = db.TimeMonthConfirmationSet.Add(new TimeMonthConfirmation { TimeMonth = row, Employee = person, ConfirmedBy = "" });
                        confirmations.Add(cr);
                    }
                    if (c.ConfirmedAt.HasValue) cr.ConfirmedAt = c.ConfirmedAt.Value;
                    if (c.ConfirmedBy != null) cr.ConfirmedBy = c.ConfirmedBy;
                    if (c.Hours.HasValue) cr.Hours = c.Hours.Value;
                    if (c.Logs.HasValue) cr.Logs = c.Logs.Value;
                }
                foreach (var e in x.Events ?? new List<RecMonthEventDto>())
                {
                    r.Of("month history").InFile++;
                    var er = events.FirstOrDefault(y => y.Locked == e.Locked && Near(y.At, e.At));
                    r.Count("month history", er == null);
                    if (er == null)
                    {
                        er = db.TimeMonthEventSet.Add(new TimeMonthEvent { TimeMonth = row, At = e.At, Locked = e.Locked, By = "", Reason = "" });
                        events.Add(er);
                    }
                    if (e.By != null) er.By = e.By;
                    if (e.Reason != null) er.Reason = e.Reason;
                }
            }
            if (keptUnlocked > 0) r.Warnings.Add($"months: {keptUnlocked} locked here and unlocked in the file left locked (an import never unlocks a month; a manager unlocks it with a reason)");
            if (dry) return;
            db.SaveChanges();
            MonthClose.Forget();
        }
    }

    public static DateTime? MonthOfPeriod(string period) =>
        YamlIo.Has(period) && DateTime.TryParseExact(period.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m : (DateTime?)null;
}
