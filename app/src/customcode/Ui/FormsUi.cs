namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class FormsUi
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static string Days => "days";

    public static string Sub(params string[] parts) =>
        string.Join(" · ", (parts ?? Array.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));

    public static Case Seen(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && Scope.CanView(db, ctx, c) ? c : null!;

    public static WorkItem Seen(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && WorkItemInbox.CanOpen(db, ctx, w) ? w : null!;

    public static Milestone Seen(AppDatabase db, IBusinessContext ctx, Milestone m) =>
        m != null && m.Case != null && Scope.CanView(db, ctx, m.Case) ? m : null!;

    public static CaseDocument Seen(AppDatabase db, IBusinessContext ctx, CaseDocument d) =>
        d != null && Scope.CanView(db, ctx, d) ? d : null!;

    public static Proposal Seen(AppDatabase db, IBusinessContext ctx, Proposal p) =>
        p != null && p.Case != null && Scope.CanView(db, ctx, p.Case) ? p : null!;

    public static Employee Seen(AppDatabase db, IBusinessContext ctx, Employee e) =>
        e != null && Scope.CanViewEmployee(db, ctx, e) ? e : null!;

    public static string Date(DateTime? d) =>
        d.HasValue ? $"{Lang.Day(d.Value)} ({Lang.Week(d.Value.Date)})" : "";

    public static string Task(WorkItem w) =>
        w == null ? "" : Sub(string.IsNullOrWhiteSpace(w.Code) ? w.Name : w.Code + " " + w.Name);

    public static string Due(WorkItem w) =>
        w == null ? "" : w.DueDate.HasValue ? "due " + Date(w.DueDate) : "no due date";

    public static string StateNow(WorkItem w) => w?.State == null ? "" : "now: " + w.State.Name;

    public static string ShiftSubtitle(WorkItem w) => Sub(Task(w), Due(w));

    public static string StateSubtitle(WorkItem w) => Task(w);

    public static string MessageSubtitle(Case project, WorkItem task) => Sub(project?.Name, Task(task));

    public static string Item(WorkItem w) =>
        w == null ? "" : !string.IsNullOrWhiteSpace(w.Name) ? Task(w) : !string.IsNullOrWhiteSpace(w.Title) ? w.Title : w.Subject ?? "";

    public static string PromisedSubtitle(Case c) =>
        c == null ? "" : Sub(c.Name, c.PromisedDate.HasValue ? "promised " + Date(c.PromisedDate) : "no promised date");

    public static string WeekSubtitle(Case c, DateTime? day) =>
        Sub(c?.Name, Lang.Week((day ?? DateTime.Today).Date));

    public static string WeekDayName(long day) =>
        day < 1 || day > 7 ? "" : (new[] { "Monday", "Tuesday", "Wetodayday", "Thursday", "Friday", "Saturday", "Sunday" }[day - 1]);

    public static string RepliesAs(bool identified, string name, string email) =>
        !identified || string.IsNullOrWhiteSpace(name) ? "" :
            "Replying as " + name.Trim() + (string.IsNullOrWhiteSpace(email) ? "" : " (" + email.Trim() + ")");

    public static string Milestone(Milestone m) =>
        m == null ? "" : Sub(m.Case?.Name, string.IsNullOrWhiteSpace(m.Code) ? m.Name : m.Code + " " + m.Name);

    public static string Document(CaseDocument d) => d == null ? "" : Sub(d.Case?.Name, d.Name);

    public static string ProcessSubtitle(Case c) =>
        c == null ? "" : Sub(c.Name, c.Process == null ? "" : "now: " + c.Process.Name);

    public static List<Contact> SupplierContacts(AppDatabase db, IBusinessContext ctx, Case project)
    {
        var all = Scope.Contacts(db, ctx, db.ContactSet).Where(c => c.Email != null && c.Email != "").OrderBy(c => c.Name).ToList();
        var waitedFor = new HashSet<Guid>();
        if (project != null)
        {
            var pid = project.Id;
            foreach (var id in db.WorkItemSet.Where(w => w.Case.Id == pid && w.WaitingForCompany != null).Select(w => w.WaitingForCompany.Id).ToList())
                waitedFor.Add(id);
        }
        var suppliers = all.Where(c => c.Company != null
            && (waitedFor.Contains(c.Company.Id) || CompanyRelations.Is(c.Company, CompanyRelation.SUPPLIER))).ToList();
        return suppliers.Count > 0 ? suppliers : all;
    }
}
