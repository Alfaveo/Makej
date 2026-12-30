namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

public class PmReportingDto
{
    public bool? WeeklyStatus { get; set; }
    public string StatusRecipients { get; set; }
    public bool? WeeklySummary { get; set; }
    public string SummaryRecipients { get; set; }

    public long? WeekDay { get; set; }
    public long? Hour { get; set; }

    public string LastStatusWeek { get; set; }
    public string LastSummaryWeek { get; set; }

    public bool? AutoSend { get; set; }
}

public class PmMeetingDto
{
    public string Name { get; set; }
    public DateTime Date { get; set; }

    public List<string> Participants { get; set; }

    public List<string> Contacts { get; set; }

    public List<string> RelatedProjects { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Transcript { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Summary { get; set; }
    public DateTime? DigestedAt { get; set; }

    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Feedback { get; set; }
}

public class PmProposalDto
{

    public string Kind { get; set; }

    public string State { get; set; }
    public string Title { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Detail { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Quote { get; set; }
    public string QuoteAt { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Payload { get; set; }
    public string Source { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Impact { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string DecidedBy { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Reason { get; set; }

    public string Meeting { get; set; }
    public DateTime? MeetingDate { get; set; }

    public string Table { get; set; }
    public DateTime? TableDate { get; set; }

    public string Task { get; set; }
    public string Milestone { get; set; }
}

public class PmDocumentDto
{
    public string Number { get; set; }
    public string Name { get; set; }
    public string Kind { get; set; }

    public string Template { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Body { get; set; }

    public string State { get; set; }

    public bool? Final { get; set; }
    public DateTime? SentAt { get; set; }
    public string SentTo { get; set; }

    public string SentCc { get; set; }

    public string Meeting { get; set; }
    public DateTime? MeetingDate { get; set; }

    public DateTime? PeriodFrom { get; set; }
    public DateTime? PeriodTo { get; set; }
    public DateTime? CreatedAt { get; set; }
}

public class PmEventDto
{

    public string Kind { get; set; }
    public string From { get; set; }
    public string To { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.Literal)]
    public string Reason { get; set; }
    public string Source { get; set; }
    public DateTime At { get; set; }
}

public class PmVacationDto
{
    public string Person { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public decimal? Days { get; set; }
    public decimal? Hours { get; set; }

    public string Kind { get; set; }
    public string Name { get; set; }
}

public static class ProjectRecords
{
    static string Null(string s) => string.IsNullOrEmpty(s) ? null : s;

    static List<T> NullIfEmpty<T>(List<T> list) => list == null || list.Count == 0 ? null : list;

    static bool Near(DateTime a, DateTime b) => Math.Abs((a - b).TotalSeconds) < 1;

    static bool Near(DateTime? a, DateTime? b) => a.HasValue && b.HasValue && Near(a.Value, b.Value);

    static string ContactKey(Contact c) => c == null ? null : (YamlIo.Has(c.Email) ? c.Email : c.Name);

    static string ProjectKey(Case c) => YamlIo.Has(c.Number) ? c.Number : c.Name;

    static bool Mine(Tenant row, Tenant t) => TenantConfig.Mine(row, t);

    public static List<PmGateItemDto> GateItems(AppDatabase db, Milestone m)
    {
        var mid = m.Id;
        return NullIfEmpty(db.GateItemSet.Where(x => x.Milestone.Id == mid).OrderBy(x => x.Order).ToList()
            .Select(x => new PmGateItemDto { Order = x.Order, Text = x.Text, Done = x.Done ? true : (bool?)null, DoneBy = Null(x.DoneBy), DoneAt = x.DoneAt }).ToList());
    }

    public static void Export(AppDatabase db, Case c, PmProjectDto dto)
    {
        var cid = c.Id;
        var rep = db.CaseReportingSet.FirstOrDefault(x => x.Case.Id == cid);
        if (rep != null)
            dto.Reporting = new PmReportingDto
            {
                WeeklyStatus = rep.WeeklyStatus, StatusRecipients = rep.StatusRecipients, WeeklySummary = rep.WeeklySummary, SummaryRecipients = rep.SummaryRecipients,
                WeekDay = rep.WeekDay, Hour = rep.Hour, LastStatusWeek = Null(rep.LastStatusWeek), LastSummaryWeek = Null(rep.LastSummaryWeek),
                AutoSend = rep.AutoSend ? true : (bool?)null,
            };
        dto.Meetings = NullIfEmpty(ExportMeetings(db, null, c));
        dto.Proposals = NullIfEmpty(ExportProposals(db, null, c));
        dto.Documents = NullIfEmpty(ExportDocuments(db, null, c));
        dto.Events = NullIfEmpty(db.CaseEventSet.Where(x => x.Case.Id == cid).ToList().OrderBy(x => x.CreatedDate).Select(x => new PmEventDto
        {
            Kind = x.Kind?.Code, From = Null(x.From), To = Null(x.To), Reason = Null(YamlIo.Text(x.Reason)), Source = Null(x.Source), At = x.CreatedDate,
        }).ToList());
    }

    public static List<PmMeetingDto> ExportMeetings(AppDatabase db, Tenant t, Case c)
    {
        var cid = c?.Id;
        var rows = c != null ? db.MeetingSet.Where(x => x.Projects.Any(p => p.Id == cid)).ToList().Where(x => MeetingCases.First(x)?.Id == cid).ToList()
            : db.MeetingSet.Where(x => !x.Projects.Any()).ToList().Where(x => Mine(x.Tenant, t)).ToList();
        return rows.OrderBy(x => x.Date).ThenBy(x => x.Name).Select(x => new PmMeetingDto
        {
            Name = x.Name, Date = x.Date,
            Participants = NullIfEmpty((x.Participants ?? new List<Employee>()).Select(e => e.Name).OrderBy(n => n).ToList()),
            Contacts = NullIfEmpty((x.ContactParticipants ?? new List<Contact>()).Select(ContactKey).OrderBy(n => n).ToList()),
            RelatedProjects = NullIfEmpty(MeetingCases.Of(x).Where(p => p.Id != cid).Select(ProjectKey).OrderBy(n => n).ToList()),
            Transcript = Null(YamlIo.Text(x.Transcript)), Summary = Null(YamlIo.Text(x.Summary)), DigestedAt = x.DigestedAt,
        }).ToList();
    }

    public static List<PmDocumentDto> ExportDocuments(AppDatabase db, Tenant t, Case c)
    {
        var cid = c?.Id;
        var rows = c != null ? db.CaseDocumentSet.Where(x => x.Case.Id == cid).ToList() : db.CaseDocumentSet.Where(x => x.Case == null).ToList().Where(x => Mine(x.Tenant, t)).ToList();
        return rows.OrderBy(x => x.CreatedDate).ThenBy(x => x.Number).Select(x => new PmDocumentDto
        {
            Number = Null(x.Number), Name = x.Name, Kind = Null(x.Kind), Template = x.Template?.Code, Body = YamlIo.Text(x.Body), State = x.State?.Code,
            SentAt = x.SentAt, SentTo = Null(x.SentTo), SentCc = Null(x.SentCc), Meeting = x.Meeting?.Name, MeetingDate = x.Meeting?.Date, PeriodFrom = x.PeriodFrom?.Date, PeriodTo = x.PeriodTo?.Date, CreatedAt = x.CreatedDate,
        }).ToList();
    }

    public static List<PmProposalDto> ExportProposals(AppDatabase db, Tenant t, Case c)
    {
        var cid = c?.Id;
        var rows = c != null ? db.ProposalSet.Where(x => x.Case.Id == cid).ToList() : db.ProposalSet.Where(x => x.Case == null).ToList().Where(x => Mine(x.Tenant, t)).ToList();
        return rows.OrderBy(x => x.CreatedDate).ThenBy(x => x.Title).Select(x => new PmProposalDto
        {
            Kind = x.Kind?.Code, State = x.State?.Code, Title = x.Title, Detail = Null(YamlIo.Text(x.Detail)), Quote = Null(YamlIo.Text(x.Quote)), QuoteAt = Null(x.QuoteAt),
            Payload = Null(x.Payload), Source = Null(x.Source), Impact = Null(YamlIo.Text(x.Impact)), DecidedAt = x.DecidedAt, DecidedBy = Null(x.DecidedBy), Reason = Null(YamlIo.Text(x.Reason)),
            Meeting = x.Meeting?.Name, MeetingDate = x.Meeting?.Date, Task = x.WorkItem == null ? null : PlanImport.TaskKey(x.WorkItem), Milestone = x.Milestone?.Code,
            Table = x.PlanUpdate == null ? null : x.PlanUpdate.FileName ?? "", TableDate = x.PlanUpdate?.CreatedDate,
        }).ToList();
    }

    static List<Employee> PeopleOf(AppDatabase db, Tenant t) => Scope.PeopleOf(db, t, db.EmployeeSet.ToList(), inactiveMembersToo: true);

    public static List<PmVacationDto> ExportVacations(AppDatabase db, Tenant t)
    {
        var ids = new HashSet<Guid>(PeopleOf(db, t).Select(e => e.Id));
        return db.VacationSet.ToList().Where(v => v.Employee != null && ids.Contains(v.Employee.Id)).OrderBy(v => v.Employee.Name).ThenBy(v => v.DateFrom)
            .Select(v => new PmVacationDto { Person = v.Employee.Name, From = v.DateFrom, To = v.DateTo, Days = v.Days, Hours = v.Hours, Kind = v.Kind?.Code, Name = Null(v.Name) }).ToList();
    }

    public static void Import(AppDatabase db, Tenant t, Case c, PmProjectDto p, ImportReport r, bool dry)
    {
        GateItemsOf(db, c, p.Milestones, r, dry);
        Reporting(db, c, p.Reporting, r, dry);
        ProposalsOf(db, t, c, p.Proposals, r, dry);
        Documents(db, t, c, p.Documents, r, dry);
        Events(db, c, p.Events, r, dry);
        if (!dry) db.SaveChanges();
    }

    static void GateItemsOf(AppDatabase db, Case c, List<PmMilestoneDto> list, ImportReport r, bool dry)
    {
        var cid = c.Id;
        var milestones = db.MilestoneSet.Where(m => m.Case.Id == cid).ToList();
        foreach (var x in (list ?? new List<PmMilestoneDto>()).Where(x => x.Items != null))
        {
            var m = milestones.FirstOrDefault(y => y.Code == x.Code);
            var mid = m?.Id;
            var items = m == null ? new List<GateItem>() : db.GateItemSet.Where(y => y.Milestone.Id == mid).ToList();
            var order = 0L;
            foreach (var i in x.Items)
            {
                r.Of("gate items").InFile++;
                var o = i.Order ?? ++order; order = o;
                var row = items.FirstOrDefault(y => y.Order == o) ?? items.FirstOrDefault(y => YamlIo.Same(y.Text, i.Text));
                r.Count("gate items", row == null);
                if (dry || m == null) continue;
                if (row == null) { row = db.GateItemSet.Add(new GateItem { Milestone = m, Order = o, Text = i.Text ?? "", DoneBy = "" }); items.Add(row); }
                row.Order = o;
                if (i.Text != null) row.Text = i.Text;
                row.Done = i.Done ?? false;
                if (i.DoneBy != null) row.DoneBy = i.DoneBy;
                if (i.DoneAt.HasValue) row.DoneAt = i.DoneAt;
            }
        }
    }

    static void Reporting(AppDatabase db, Case c, PmReportingDto x, ImportReport r, bool dry)
    {
        if (x == null) return;
        r.Of("report settings").InFile++;
        var row = StatusReports.SettingsOf(db, c);
        r.Count("report settings", row == null);
        if (dry) return;
        row ??= StatusReports.EnsureSettings(db, c);
        void Apply()
        {
            if (x.WeeklyStatus.HasValue) row.WeeklyStatus = x.WeeklyStatus.Value;
            if (x.StatusRecipients != null) row.StatusRecipients = x.StatusRecipients;
            if (x.WeeklySummary.HasValue) row.WeeklySummary = x.WeeklySummary.Value;
            if (x.SummaryRecipients != null) row.SummaryRecipients = x.SummaryRecipients;
            if (x.WeekDay.HasValue) row.WeekDay = x.WeekDay.Value;
            if (x.Hour.HasValue) row.Hour = x.Hour.Value;
            if (x.LastStatusWeek != null) row.LastStatusWeek = x.LastStatusWeek;
            if (x.LastSummaryWeek != null) row.LastSummaryWeek = x.LastSummaryWeek;
            if (x.AutoSend.HasValue) row.AutoSend = x.AutoSend.Value;
        }
        Apply();

        db.SaveChanges();
        Apply();
    }

    static Meeting MeetingOf(AppDatabase db, Case c, Tenant t, string name, DateTime? date, List<Case> related = null)
    {
        if (!YamlIo.Has(name)) return null;
        var n = name.Trim();
        var cid = c?.Id;
        var rows = c != null ? db.MeetingSet.Where(x => x.Name == n && x.Projects.Any(p => p.Id == cid)).ToList() : db.MeetingSet.Where(x => x.Name == n).ToList().Where(x => Mine(x.Tenant, t)).ToList();
        var found = rows.FirstOrDefault(x => !date.HasValue || Near(x.Date, date.Value)) ?? (date.HasValue ? null : rows.FirstOrDefault());
        if (found != null || c == null || !date.HasValue) return found;

        var near = db.MeetingSet.Where(x => x.Name == n).ToList().Where(x => Mine(MeetingCases.TenantOf(x), t ?? c.Tenant) && Near(x.Date, date.Value)).ToList();
        if (related == null) return near.OrderBy(x => MeetingCases.IsGeneral(x) ? 1 : 0).FirstOrDefault();

        var ids = related.Select(x => x.Id).ToList();
        return near.FirstOrDefault(x => MeetingCases.Of(x).Any(p => ids.Contains(p.Id)));
    }

    public static void Meetings(AppDatabase db, Tenant t, Case c, List<PmMeetingDto> list, ImportReport r, bool dry)
    {
        if (list == null || list.Count == 0) return;
        var companies = new HashSet<Guid>(Scope.TenantCompanies(db, t, db.CompanySet).Select(x => x.Id).ToList());
        var contacts = db.ContactSet.Where(x => x.Company != null).ToList().Where(x => companies.Contains(x.Company.Id)).ToList();
        var projects = Scope.TenantProjects(db, t, db.CaseSet).ToList();
        foreach (var x in list)
        {
            r.Of("meetings").InFile++;
            if (!YamlIo.Has(x.Name)) { r.Warnings.Add("a meeting without a name - left out"); continue; }
            var related = (x.RelatedProjects ?? new List<string>()).Select(n => projects.FirstOrDefault(y => YamlIo.Has(y.Number) && YamlIo.Same(y.Number, n)) ?? projects.FirstOrDefault(y => YamlIo.Same(y.Name, n))).Where(p => p != null).ToList();
            var row = MeetingOf(db, c, t, x.Name, x.Date, related);
            r.Count("meetings", row == null);
            if (dry) continue;
            if (row == null)
            {

                Meeting added = null;
                MeetingRules.Importing(() =>
                {
                    added = db.MeetingSet.Add(new Meeting { Name = x.Name.Trim(), Date = x.Date, Tenant = c?.Tenant ?? t, Transcript = "", Summary = "", Feedback = "" });
                    if (c != null) MeetingCases.Add(added, c);
                    db.SaveChanges();
                });
                row = added;
            }
            row.Date = x.Date;
            if (c != null) MeetingCases.Add(row, c);
            if (x.Transcript != null) row.Transcript = YamlIo.Text(x.Transcript);
            if (x.Summary != null) row.Summary = YamlIo.Text(x.Summary);
            if (x.DigestedAt.HasValue) row.DigestedAt = x.DigestedAt;
            if (!string.IsNullOrWhiteSpace(x.Feedback)) { row.Feedback = YamlIo.Text(x.Feedback); row.FeedbackAt ??= x.DigestedAt ?? DateTime.Now; }
            if (x.Participants != null)
            {
                row.Participants ??= new List<Employee>();
                foreach (var n in x.Participants)
                {
                    var e = PlanImport.PersonOf(db, c?.Tenant ?? t, n);
                    if (e == null) r.Warnings.Add($"meeting {x.Name}: participant '{n}' not found");
                    else if (!row.Participants.Any(y => y.Id == e.Id)) row.Participants.Add(e);
                }
            }
            if (x.Contacts != null)
            {
                row.ContactParticipants ??= new List<Contact>();
                foreach (var n in x.Contacts)
                {
                    var k = contacts.FirstOrDefault(y => YamlIo.Has(y.Email) && YamlIo.Same(y.Email, n)) ?? contacts.FirstOrDefault(y => YamlIo.Same(y.Name, n));
                    if (k == null) r.Warnings.Add($"meeting {x.Name}: contact '{n}' not found");
                    else if (!row.ContactParticipants.Any(y => y.Id == k.Id)) row.ContactParticipants.Add(k);
                }
            }
            if (x.RelatedProjects != null)
            {
                row.Projects ??= new List<Case>();
                foreach (var n in x.RelatedProjects)
                {
                    var p = projects.FirstOrDefault(y => YamlIo.Has(y.Number) && YamlIo.Same(y.Number, n)) ?? projects.FirstOrDefault(y => YamlIo.Same(y.Name, n));
                    if (p == null) r.Warnings.Add($"meeting {x.Name}: related project '{n}' not found");
                    else if (!row.Projects.Any(y => y.Id == p.Id)) row.Projects.Add(p);
                }
            }
            db.SaveChanges();
        }
    }

    public static void ProposalsOf(AppDatabase db, Tenant t, Case c, List<PmProposalDto> list, ImportReport r, bool dry)
    {
        if (list == null || list.Count == 0) return;
        var cid = c?.Id;
        var existing = c != null ? db.ProposalSet.Where(x => x.Case.Id == cid).ToList() : db.ProposalSet.Where(x => x.Case == null).ToList().Where(x => Mine(x.Tenant, t)).ToList();
        var work = WorkItemKind.WORK;
        var tasks = c == null ? new List<WorkItem>() : db.WorkItemSet.Where(w => w.Case.Id == cid && w.Kind == work).ToList();
        var milestones = c == null ? new List<Milestone>() : db.MilestoneSet.Where(m => m.Case.Id == cid).ToList();
        foreach (var x in list)
        {
            r.Of("proposals").InFile++;
            var kind = YamlIo.Code<ProposalKind>(x.Kind);
            if (kind == null || !YamlIo.Has(x.Title)) { r.Warnings.Add($"proposal '{x.Title}': unknown kind '{x.Kind}' or no title - left out"); continue; }
            var row = existing.FirstOrDefault(y => y.Kind == kind && YamlIo.Same(y.Title, x.Title) && (y.QuoteAt ?? "") == (x.QuoteAt ?? "") && YamlIo.Same(y.Quote, x.Quote));
            r.Count("proposals", row == null);
            if (dry) continue;
            if (row == null)
            {
                row = db.ProposalSet.Add(new Proposal
                {
                    Case = c, Tenant = c?.Tenant ?? t, Kind = kind, State = ProposalState.PROPOSED, Title = x.Title.Trim(), Detail = "", Quote = YamlIo.Text(x.Quote) ?? "",
                    QuoteAt = x.QuoteAt ?? "", Payload = "", Key = Proposals.KeyOf(c, kind.Code, x.Title, x.Quote), Source = "IMPORT", DecidedBy = "", Reason = "", Impact = "",
                });
                existing.Add(row);
            }
            if (YamlIo.Has(x.State)) row.State = YamlIo.Code<ProposalState>(x.State) ?? row.State;
            if (x.Detail != null) row.Detail = YamlIo.Text(x.Detail);
            if (x.Payload != null) row.Payload = x.Payload;
            if (YamlIo.Has(x.Source)) row.Source = x.Source;
            if (x.Impact != null) row.Impact = YamlIo.Text(x.Impact);
            if (x.DecidedAt.HasValue) row.DecidedAt = x.DecidedAt;
            if (x.DecidedBy != null) row.DecidedBy = x.DecidedBy;
            if (x.Reason != null) row.Reason = YamlIo.Text(x.Reason);
            if (YamlIo.Has(x.Meeting))
            {
                row.Meeting = MeetingOf(db, c, t, x.Meeting, x.MeetingDate);
                if (row.Meeting == null) r.Warnings.Add($"proposal '{x.Title}': meeting '{x.Meeting}' not found");
            }
            if (x.Table != null && x.TableDate.HasValue && c != null) row.PlanUpdate = PlanUpdates.ForImport(db, c, t, x.Table, x.TableDate);
            if (YamlIo.Has(x.Task)) row.WorkItem = tasks.FirstOrDefault(w => YamlIo.Same(w.Code, x.Task)) ?? tasks.FirstOrDefault(w => string.IsNullOrEmpty(w.Code) && YamlIo.Same(w.Name, x.Task));
            if (YamlIo.Has(x.Milestone)) row.Milestone = milestones.FirstOrDefault(m => m.Code == x.Milestone);
        }
        db.SaveChanges();
    }

    public static void Documents(AppDatabase db, Tenant t, Case c, List<PmDocumentDto> list, ImportReport r, bool dry)
    {
        if (list == null || list.Count == 0) return;
        var cid = c?.Id;
        var existing = c != null ? db.CaseDocumentSet.Where(x => x.Case.Id == cid).ToList() : db.CaseDocumentSet.Where(x => x.Case == null).ToList().Where(x => Mine(x.Tenant, t)).ToList();
        var created = new List<(CaseDocument Row, DateTime At)>();
        foreach (var x in list)
        {
            r.Of("documents").InFile++;
            var meeting = YamlIo.Has(x.Meeting) ? MeetingOf(db, c, t, x.Meeting, x.MeetingDate) : null;
            if (c == null && meeting == null) { r.Warnings.Add($"document '{x.Number ?? x.Name}': no project and no meeting found - left out"); continue; }
            var row = YamlIo.Has(x.Number) ? existing.FirstOrDefault(y => YamlIo.Same(y.Number, x.Number) && (c != null || y.Meeting?.Id == meeting.Id))
                : existing.FirstOrDefault(y => !YamlIo.Has(y.Number) && YamlIo.Same(y.Name, x.Name) && (!x.CreatedAt.HasValue || Near(y.CreatedDate, x.CreatedAt.Value)));
            r.Count("documents", row == null);
            if (dry) continue;
            if (row == null)
            {
                row = db.CaseDocumentSet.Add(new CaseDocument { Case = c, Tenant = c?.Tenant ?? meeting?.Tenant ?? t, Meeting = meeting, State = CaseDocumentState.DRAFT, Number = x.Number ?? "", Name = x.Name ?? x.Number ?? "", Kind = "", Body = "", SentTo = "" });
                existing.Add(row);
                if (x.CreatedAt.HasValue) { row.CreatedDate = x.CreatedAt.Value; created.Add((row, x.CreatedAt.Value)); }
            }
            if (x.Name != null) row.Name = x.Name;
            if (x.Kind != null) row.Kind = x.Kind;
            if (x.Body != null) row.Body = YamlIo.Text(x.Body);
            if (x.SentAt.HasValue) row.SentAt = x.SentAt;
            if (x.SentTo != null) row.SentTo = x.SentTo;
            if (x.SentCc != null) row.SentCc = x.SentCc;

            var state = YamlIo.Has(x.State) ? YamlIo.Code<CaseDocumentState>(x.State) : null;
            if (YamlIo.Has(x.State) && state == null) r.Warnings.Add($"document '{x.Number ?? x.Name}': unknown state '{x.State}'");
            if (state == null && x.Final.HasValue) state = CaseDocuments.StateOf(x.Final.Value, row.SentAt);
            if (row.SentAt.HasValue) state = CaseDocumentState.SENT;
            if (state != null) CaseDocuments.SetState(SystemState.Mark(row), state);
            if (YamlIo.Has(x.Meeting))
            {
                row.Meeting = meeting;
                if (row.Meeting == null) r.Warnings.Add($"document '{x.Number ?? x.Name}': meeting '{x.Meeting}' not found");
            }
            if (x.PeriodFrom.HasValue) row.PeriodFrom = x.PeriodFrom.Value.Date;
            if (x.PeriodTo.HasValue) row.PeriodTo = x.PeriodTo.Value.Date;
            if (YamlIo.Has(x.Template))
            {
                var code = x.Template.Trim();
                row.Template = TenantConfig.Of(t, db.DocumentTemplateSet).FirstOrDefault(d => d.Code == code);
            }
        }
        if (dry) return;
        db.SaveChanges();
        foreach (var (row, at) in created) row.CreatedDate = at;
        db.SaveChanges();
    }

    static void Events(AppDatabase db, Case c, List<PmEventDto> list, ImportReport r, bool dry)
    {
        if (list == null || list.Count == 0) return;
        var cid = c.Id;
        var existing = db.CaseEventSet.Where(x => x.Case.Id == cid).ToList();
        var created = new List<(CaseEvent Row, DateTime At)>();
        foreach (var x in list)
        {
            r.Of("history").InFile++;
            var kind = YamlIo.Code<CaseEventKind>(x.Kind);
            if (kind == null) { r.Warnings.Add($"{c.Name}: history event of unknown kind '{x.Kind}' - left out"); continue; }
            var row = existing.FirstOrDefault(y => y.Kind == kind && (y.From ?? "") == (x.From ?? "") && (y.To ?? "") == (x.To ?? "") && Near(y.CreatedDate, x.At));
            r.Count("history", row == null);
            if (dry || row != null) continue;
            row = db.CaseEventSet.Add(new CaseEvent { Case = c, Tenant = c.Tenant, Kind = kind, From = x.From ?? "", To = x.To ?? "", Reason = YamlIo.Text(x.Reason) ?? "", Source = x.Source ?? "", CreatedDate = x.At });
            existing.Add(row);
            created.Add((row, x.At));
        }
        if (dry || created.Count == 0) return;
        db.SaveChanges();
        foreach (var (row, at) in created) row.CreatedDate = at;
        db.SaveChanges();
    }

    public static void Vacations(AppDatabase db, Tenant t, List<PmVacationDto> list, ImportReport r, bool dry)
    {
        foreach (var x in list ?? new List<PmVacationDto>())
        {
            r.Of("vacations").InFile++;
            var e = PlanImport.PersonOf(db, t, x.Person);
            if (e == null) { r.Warnings.Add($"vacation: person '{x.Person}' not found (import settings first)"); continue; }
            var eid = e.Id; var from = x.From;
            var row = db.VacationSet.Where(v => v.Employee.Id == eid).ToList().FirstOrDefault(v => v.DateFrom.Date == from.Date);
            r.Count("vacations", row == null);
            if (dry) continue;

            row ??= db.VacationSet.Add(new Vacation { Employee = e, DateFrom = x.From.Date, DateTo = x.To.Date, Name = x.Name ?? "", Kind = AbsenceKind.VACATION });
            row.DateFrom = x.From.Date; row.DateTo = x.To.Date;
            if (x.Days.HasValue) row.Days = x.Days.Value;
            if (x.Hours.HasValue) row.Hours = x.Hours.Value;
            if (x.Name != null) row.Name = x.Name;
            if (YamlIo.Has(x.Kind)) row.Kind = YamlIo.Code<AbsenceKind>(x.Kind) ?? row.Kind;
        }
        if (!dry) db.SaveChanges();
    }
}
