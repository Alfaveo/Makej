namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class DocumentMail
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    static Tenant TenantOf(AppDatabase db, CaseDocument d) => d?.Tenant ?? (d?.Case == null ? CaseDocuments.TenantOf(d) : Scope.TenantOf(db, d.Case));

    public static bool IsMinutes(CaseDocument d) => d != null && string.Equals((d.Kind ?? "").Trim(), MeetingMinutes.Kind, StringComparison.OrdinalIgnoreCase);

    public static bool CanSend(AppDatabase db, IBusinessContext ctx, CaseDocument d) =>
        d != null && d.SentAt == null && CaseDocuments.CanChangeState(db, ctx, d);

    public static string EmailOf(Employee e)
    {
        var a = (e?.Account?.Email ?? "").Trim();
        if (a.Contains("@")) return a;
        var p = (e?.PrivateEmail ?? "").Trim();
        return p.Contains("@") ? p : "";
    }

    public static string EmailOf(Contact k)
    {
        var a = (k?.Email ?? "").Trim();
        return a.Contains("@") ? a : "";
    }

    public static IQueryable<Employee> PeopleOptions(AppDatabase db, IBusinessContext ctx) =>
        Scope.ActiveEmployees(db, ctx, db.EmployeeSet).Where(e => e.Account.Email.Contains("@") || e.PrivateEmail.Contains("@")).OrderBy(e => e.Name);

    public static IQueryable<Contact> ContactOptions(AppDatabase db, IBusinessContext ctx) =>
        Scope.Contacts(db, ctx, db.ContactSet).Where(k => k.Email.Contains("@")).OrderBy(k => k.Name);

    public static bool Allowed(AppDatabase db, IBusinessContext ctx, IEnumerable<Employee> people, IEnumerable<Contact> contacts)
    {
        var pids = (people ?? new List<Employee>()).Where(e => e != null).Select(e => e.Id).Distinct().ToList();
        var kids = (contacts ?? new List<Contact>()).Where(k => k != null).Select(k => k.Id).Distinct().ToList();
        return (pids.Count == 0 || Scope.ActiveEmployees(db, ctx, db.EmployeeSet).Count(e => pids.Contains(e.Id)) == pids.Count)
            && (kids.Count == 0 || Scope.Contacts(db, ctx, db.ContactSet).Count(k => kids.Contains(k.Id)) == kids.Count);
    }

    public static (List<Employee> People, List<Contact> Contacts, string Emails) DefaultTo(AppDatabase db, IBusinessContext ctx, CaseDocument d)
    {
        var none = (new List<Employee>(), new List<Contact>(), "");
        if (d == null) return none;
        var people = Scope.ActiveEmployees(db, ctx, db.EmployeeSet).ToList();
        var contacts = Scope.Contacts(db, ctx, db.ContactSet).Where(k => k.Email.Contains("@")).ToList();
        var sender = ctx == null ? null : TenantContext.EmployeeOf(db, ctx);
        var cc = CcCandidates(db, ctx, d).Select(e => e.Id).ToList();
        if (IsMinutes(d) && d.Meeting != null)
        {
            var pids = (d.Meeting.Participants ?? new List<Employee>()).Where(e => e != null).Select(e => e.Id).ToList();
            var kids = (d.Meeting.ContactParticipants ?? new List<Contact>()).Where(k => k != null).Select(k => k.Id).ToList();
            var p = people.Where(e => pids.Contains(e.Id) && EmailOf(e) != "" && (sender == null || e.Id != sender.Id)).OrderBy(e => e.Name).ToList();
            var k = contacts.Where(x => kids.Contains(x.Id)).OrderBy(x => x.Name).ToList();
            var others = p.Where(e => !cc.Contains(e.Id)).ToList();
            if (others.Count + k.Count > 0) return (others, k, "");
            if (p.Count > 0) return (p, k, "");
        }
        var toPeople = new List<Employee>();
        var toContacts = new List<Contact>();
        var other = new List<string>();
        foreach (var a in StatusReports.Addresses(StatusReports.RecipientsFor(db, d)))
        {
            var e = people.FirstOrDefault(x => string.Equals(EmailOf(x), a, StringComparison.OrdinalIgnoreCase));
            var k = e == null ? contacts.FirstOrDefault(x => string.Equals(EmailOf(x), a, StringComparison.OrdinalIgnoreCase)) : null;
            if (e != null) { if (!toPeople.Contains(e)) toPeople.Add(e); }
            else if (k != null) { if (!toContacts.Contains(k)) toContacts.Add(k); }
            else other.Add(a);
        }
        return (toPeople, toContacts, string.Join(", ", other));
    }

    static List<Employee> CcCandidates(AppDatabase db, IBusinessContext ctx, CaseDocument d)
    {
        var c = d?.Case;
        if (c == null) return new List<Employee>();
        var people = Scope.ActiveEmployees(db, ctx, db.EmployeeSet);
        var wanted = new List<Employee>();
        if (c.Owner != null) { var oid = c.Owner.Id; var o = people.FirstOrDefault(e => e.Id == oid); if (o != null) wanted.Add(o); }

        var sponsor = SponsorName(c.Sponsor);
        if (sponsor != "")
        {
            var s = people.Where(e => e.Name == sponsor).ToList();
            if (s.Count == 1 && !wanted.Any(w => w.Id == s[0].Id)) wanted.Add(s[0]);
        }
        var sender = ctx == null ? null : TenantContext.EmployeeOf(db, ctx);
        return wanted.Where(e => EmailOf(e) != "" && (sender == null || e.Id != sender.Id)).ToList();
    }

    public static List<Employee> DefaultCc(AppDatabase db, IBusinessContext ctx, CaseDocument d)
    {
        var to = DefaultTo(db, ctx, d);
        var toMails = new HashSet<string>(to.People.Select(e => EmailOf(e)).Concat(to.Contacts.Select(k => EmailOf(k)))
            .Concat(StatusReports.Addresses(to.Emails)), StringComparer.OrdinalIgnoreCase);
        return CcCandidates(db, ctx, d).Where(e => !toMails.Contains(EmailOf(e))).ToList();
    }

    public static string SponsorName(string sponsor)
    {
        var s = (sponsor ?? "").Trim();
        var at = s.IndexOf('(');
        return (at > 0 ? s.Substring(0, at) : s).Trim();
    }

    public static string DefaultSubject(AppDatabase db, CaseDocument d)
    {
        if (d == null) return "";
        var t = TenantOf(db, d);
        var c = d.Case;
        if (IsMinutes(d) && d.Meeting != null)
            return "Minutes: " + MeetingMinutes.OptionLabel(d.Meeting, ProjectWatch.Czech(t));
        if (d.Kind == StatusReports.SummaryKind) return $"{c?.Name} – management summary ({d.Name})";
        return StatusShare.Subject(d);
    }

    public static string DefaultText(AppDatabase db, CaseDocument d) => DefaultText(db, null, d);

    public static string DefaultText(AppDatabase db, IBusinessContext ctx, CaseDocument d)
    {
        if (d == null) return "";
        var t = TenantOf(db, d);
        var c = d.Case;
        var sender = ctx == null ? null : TenantContext.EmployeeOf(db, ctx);
        var owner = sender?.Name ?? (string.IsNullOrWhiteSpace(ctx?.User?.Name) ? (c?.Owner?.Name ?? "") : ctx.User.Name);
        if (d.Kind == StatusReports.SummaryKind)
            return $"Hello,\n\nplease find attached the management summary of the project {c?.Name} ({d.Name}).\n\n{owner}".TrimEnd();
        string what;
        if (IsMinutes(d) && d.Meeting != null)
            what = $"the minutes of the meeting {d.Meeting.Name} of {Lang.Date(false, d.Meeting.Date)}";
        else if (d.Kind == StatusReports.StatusKind)
            what = $"the weekly status of the project {c?.Name} ({d.Name})";
        else
            what = $"the document {d.Name} of the project {c?.Name}";
        return $"Hello,\n\nplease find attached {what}.\n\n{owner}".TrimEnd();
    }

    public static string TextHtml(string text)
    {
        var blocks = System.Text.RegularExpressions.Regex.Split((text ?? "").Replace("\r", "").Trim(), "\n\\s*\n")
            .Select(b => b.Trim()).Where(b => b != "").ToList();
        return string.Concat(blocks.Select(b => "<p>" + string.Join("<br>", b.Split('\n').Select(l => CaseDocuments.Html(l.TrimEnd()))) + "</p>"));
    }

    public static List<string> Copies(IEnumerable<string> peopleEmails, string handWritten, IEnumerable<string> to)
    {
        var skip = new HashSet<string>(to ?? new string[0], StringComparer.OrdinalIgnoreCase);
        return (peopleEmails ?? new string[0]).Select(x => (x ?? "").Trim()).Where(x => x.Contains("@"))
            .Concat(StatusReports.Addresses(handWritten))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(x => !skip.Contains(x)).ToList();
    }

    public static List<string> Recipients(IEnumerable<string> chosenEmails, string handWritten) =>
        (chosenEmails ?? new string[0]).Select(x => (x ?? "").Trim()).Where(x => x.Contains("@"))
            .Concat(StatusReports.Addresses(handWritten)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    static List<string> ChosenEmails(AppDatabase db, IBusinessContext ctx, IEnumerable<Employee> people, IEnumerable<Contact> contacts)
    {
        if (!Allowed(db, ctx, people, contacts))
            throw new BusinessException("Only active people and contacts of the company can be chosen.");
        var p = (people ?? new List<Employee>()).Where(e => e != null).ToList();
        var k = (contacts ?? new List<Contact>()).Where(x => x != null).ToList();
        var noMail = p.Where(e => EmailOf(e) == "").Select(e => e.Name).Concat(k.Where(x => EmailOf(x) == "").Select(x => x.Name)).ToList();
        if (noMail.Count > 0) throw new BusinessException("No e-mail address: " + string.Join(", ", noMail));
        return p.Select(e => EmailOf(e)).Concat(k.Select(x => EmailOf(x))).ToList();
    }

    public static string Send(AppDatabase db, IBusinessContext ctx, CaseDocument d,
        IEnumerable<Employee> toPeople, IEnumerable<Contact> toContacts, string toEmails,
        IEnumerable<Employee> ccPeople, IEnumerable<Contact> ccContacts, string ccEmails, string subject, string text)
    {
        if (d == null) throw new BusinessException("No document.");
        if (d.SentAt != null) throw new BusinessException("The document has been sent already.");
        if (!CanSend(db, ctx, d)) throw new BusinessException("You can't send documents of this project.");
        var toList = Recipients(ChosenEmails(db, ctx, toPeople, toContacts), toEmails);
        if (toList.Count == 0) throw new BusinessException("Choose or enter at least one recipient.");
        var cc = Copies(ChosenEmails(db, ctx, ccPeople, ccContacts), ccEmails, toList);

        (string Name, byte[] Content)? pdf = null;
        var fresh = true;
        if (!StatusShare.HasPdf(d) || (d.Kind != StatusReports.StatusKind && d.Kind != StatusReports.SummaryKind))
        {
            if (string.IsNullOrWhiteSpace(d.Body)) throw new BusinessException("The document has no text to make a PDF of.");

            var bytes = StatusReports.TryPdf(() => d.Kind == StatusReports.StatusKind ? StatusReports.Pdf(d.Body) : CaseDocuments.Pdf(TenantOf(db, d), d.Name, d.Number, d.Body), d.Number);
            if (bytes == null || bytes.Length == 0)
                throw new BusinessException("The PDF of the document could not be made (the PDF tool does not run on this instance, e.g. a local one), so it was not sent.");
            var stem = new string((d.Number ?? "dokument").Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '-').ToArray());
            d.File.AddRevision(stem + ".pdf", bytes);
            pdf = (stem + ".pdf", bytes);
            fresh = false;
        }
        var body = string.IsNullOrWhiteSpace(text) ? null : TextHtml(text);
        StatusReports.Send(db, ctx, d, string.Join(", ", toList), fresh, pdf, cc.Count == 0 ? null : string.Join(", ", cc), subject, body);
        d.SentCc = string.Join(", ", cc);
        var t = TenantOf(db, d);
        var who = ctx?.User?.Name ?? "";
        CaseEvents.Record(db, d.Case, CaseEventKind.NOTE, "", $"{d.Number} {d.Name}: sent".Trim(),
            $"To: {d.SentTo}" + (cc.Count == 0 ? "" : $"; cc: {d.SentCc}")
            + (who == "" ? "" : $"; sent by {who}"), "HUMAN");
        return "Sent to: " + d.SentTo + (cc.Count == 0 ? "" : "; copy: " + d.SentCc);
    }
}
