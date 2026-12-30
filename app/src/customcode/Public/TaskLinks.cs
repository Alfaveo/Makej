namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Globalization;
using System.Linq;

public static class TaskLinks
{
    public const string Purpose = "task";
    public const int ValidDays = 30;
    public const int MaxNote = 2000;
    public const int MaxToken = 200;

    public const int MaxNotesPerDay = 20;
    public const string KeyPrefix = "tasknote:";

    public enum Status { Invalid, Expired, Open, Done, Canceled }

    public sealed class Link
    {
        public Status Status = Status.Invalid;
        public WorkItem Task;
        public Employee Person;
        public Tenant Tenant;

        public string Why = "";
    }

    static Tenant TenantOf(AppDatabase db, WorkItem w) => w?.Tenant;

    static string Payload(WorkItem w, Employee e, string expiry) => w.Id.ToString("N") + "|" + e.Id.ToString("N") + "|" + expiry;

    public static string Token(AppDatabase db, WorkItem w, Employee e, DateTime? expiry = null)
    {
        if (w == null || e == null) return "";
        var date = (expiry ?? DateTime.Today.AddDays(ValidDays)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return w.Id.ToString("N") + "." + e.Id.ToString("N") + "." + date + "." + PublicPortal.Sign(db, TenantOf(db, w), Purpose, Payload(w, e, date));
    }

    public static string Url(AppDatabase db, WorkItem w, Employee e, bool note = false, DateTime? expiry = null) =>
        App.Urls.Pages.Task_Link.GeneratePublic() + "?Token=" + Uri.EscapeDataString(Token(db, w, e, expiry)) + (note ? "&Mode=note" : "");

    static string ResultUrl(string token, string result) =>
        App.Urls.Pages.Task_Link.GeneratePublic() + "?Token=" + Uri.EscapeDataString(token ?? "") + "&Result=" + result;

    public static bool IsHolder(WorkItem w, Employee e) =>
        w != null && e != null && ((w.Assignee != null && w.Assignee.Id == e.Id) || (w.CoOwnerPeople ?? new System.Collections.Generic.List<Employee>()).Any(x => x != null && x.Id == e.Id));

    public static Link Read(AppDatabase db, string token)
    {
        var r = new Link();
        var s = (token ?? "").Trim();
        if (s == "") { r.Why = "no token"; return r; }
        if (s.Length > MaxToken) { r.Why = "token too long"; return r; }
        var parts = s.Split('.');
        if (parts.Length != 4) { r.Why = "malformed token"; return r; }
        if (!Guid.TryParseExact(parts[0], "N", out var wid) || !Guid.TryParseExact(parts[1], "N", out var eid)) { r.Why = "malformed token"; return r; }
        if (!DateTime.TryParseExact(parts[2], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiry)) { r.Why = "malformed expiry"; return r; }
        var w = db.WorkItemSet.Where(x => x.Id == wid).ToList().FirstOrDefault();
        var e = db.EmployeeSet.Where(x => x.Id == eid).ToList().FirstOrDefault();
        if (w == null || e == null) { r.Why = "unknown task or person"; return r; }
        if (!PublicPortal.Verify(TenantOf(db, w), Purpose, Payload(w, e, parts[2]), parts[2], parts[3], PublicPortal.LegacyNone)) { r.Why = "the signature does not match the task and the person"; return r; }

        r.Tenant = TenantOf(db, w);
        if (!WorkItems.IsWork(w)) { r.Why = "not a work task"; return r; }
        if (r.Tenant != null && !r.Tenant.Active) { r.Why = "the company is not active"; return r; }
        r.Task = w; r.Person = e;
        if (w.State == WorkItemState.DONE) { r.Status = Status.Done; r.Why = "the task is done"; return r; }
        if (w.State == WorkItemState.DISMISSED) { r.Status = Status.Canceled; r.Why = "the task is canceled"; return r; }
        if (expiry.Date < DateTime.Today) { r.Status = Status.Expired; r.Why = "the link has expired"; return r; }
        if (e.Status != EmployeeStatus.ACTIVE) { r.Task = null; r.Why = "the person is not active"; return r; }
        if (!IsHolder(w, e)) { r.Task = null; r.Why = $"{e.Name} no longer solves or co-owns the task"; return r; }
        r.Status = Status.Open; r.Why = "";
        return r;
    }

    static Link Require(AppDatabase db, string token)
    {
        var r = Read(db, token);
        if (r.Status == Status.Open) return r;
        App.Log.Warning($"[TaskLink] refused: {r.Why}");
        if (r.Status == Status.Done) throw new BusinessException("The task is done already.");
        if (r.Status == Status.Canceled) throw new BusinessException("The task was canceled.");
        throw new BusinessException("This link is not valid or has expired.");
    }

    static string L(Link r, string en, string cs) => ProjectWatch.L(r?.Tenant, en, cs);
    static string D(Link r, DateTime? d) => d.HasValue ? Lang.Date(Lang.CsOf(r?.Tenant), d.Value) : "–";

    static string CleanNote(Link r, string note)
    {
        var n = (note ?? "").Trim();
        if (n.Length > MaxNote) throw new BusinessException($"The note is too long (at most {MaxNote} characters).");
        return n;
    }

    public static RedirectResult Done(AppDatabase db, IBusinessContext ctx, string token, string note)
    {
        var r = Require(db, token);
        var text = CleanNote(r, note);
        var w = r.Task;
        if (text != "") Note(db, r, text, true);
        WorkItems.SetState(db, ctx, w, WorkItemState.DONE, null, "LINK", r.Person.Name, r.Person);
        App.Log.Info($"[TaskLink] {DailySummaryMail.TaskLabel(w)}: done by {r.Person.Name} through the e-mail link" + (text == "" ? "." : " with a note."));
        return new RedirectResult(ResultUrl(token, "done"), RedirectResult.Target.SameTab);
    }

    public static RedirectResult AddNote(AppDatabase db, string token, string note)
    {
        var r = Require(db, token);
        var text = CleanNote(r, note);
        if (text == "") throw new BusinessException("Write the note.");
        Note(db, r, text, false);
        App.Log.Info($"[TaskLink] {DailySummaryMail.TaskLabel(r.Task)}: a note by {r.Person.Name} through the e-mail link.");
        return new RedirectResult(ResultUrl(token, "note"), RedirectResult.Target.SameTab);
    }

    static void Note(AppDatabase db, Link r, string text, bool done)
    {
        var w = r.Task; var e = r.Person; var now = DateTime.Now;
        var key = KeyPrefix + w.Id.ToString("N") + ":" + e.Id.ToString("N") + ":";
        var today = now.Date;
        if (db.WorkItemSet.Where(x => x.Key.StartsWith(key) && x.CreatedDate >= today).Count() >= MaxNotesPerDay)
            throw new BusinessException("Too many notes today - please call the project leader.");
        var line = $"{Lang.Date(Lang.CsOf(TenantOf(db, w)), now)} {now:H:mm} {e.Name}: {text}";
        w.StatusNote = string.IsNullOrWhiteSpace(w.StatusNote) ? line : w.StatusNote.TrimEnd() + "\n" + line;
        var label = DailySummaryMail.TaskLabel(w);
        var leader = Leader(w, e);
        if (leader == null)
        {
            App.Log.Info($"[TaskLink] {label}: a note by {e.Name}, no project leader to tell.");
            return;
        }
        var t = TenantOf(db, w);
        var shortText = text.Length > 160 ? text.Substring(0, 157) + "..." : text;
        WorkItemInbox.Raise(db, new WorkItemInbox.Spec
        {
            Key = key + ProjectWatch.Fnv(text).ToString("x8"),
            Kind = WorkItemKind.TASK,
            Title = done
                ? $"Done with a note from {e.Name} on the task {label}: {shortText}"
                : $"Note from {e.Name} on the task {label}: {shortText}",
            Body = "<p>" + System.Net.WebUtility.HtmlEncode(text).Replace("\n", "<br/>") + "</p><p>" + System.Net.WebUtility.HtmlEncode($"{e.Name}, {Lang.Date(false, now)} {now:H:mm}, through the link in the daily summary.") + "</p>",
            Project = w.Case,
            Assignee = leader,
            Tenant = t,
            Due = now.Date,
            Source = WorkItemInbox.SourceHuman,
        });
    }

    static Employee Leader(WorkItem w, Employee author)
    {
        var c = w.Case;
        if (c == null) return null;
        if (c.Owner != null && c.Owner.Id != author.Id) return c.Owner;
        if (c.Deputy != null && c.Deputy.Id != author.Id) return c.Deputy;
        return null;
    }

    public static string T(AppDatabase db, string token, string en, string cs) => L(Read(db, token), en, cs);

    public static bool IsOpen(AppDatabase db, string token) => Read(db, token).Status == Status.Open;

    public static bool ShowsTask(AppDatabase db, string token) => Shows(Read(db, token));

    static bool Shows(Link r) => r.Task != null && r.Status != Status.Expired && r.Status != Status.Invalid;

    public static string Title(AppDatabase db, string token) =>
        ShowsTask(db, token) ? DailySummaryMail.TaskLabel(Read(db, token).Task) : "Task";

    public static string ProjectLine(AppDatabase db, string token)
    {
        var r = Read(db, token);
        var c = Shows(r) ? r.Task.Case : null;
        return c == null ? "" : "Project: " + WorkItemInbox.ProjectLabel(c);
    }

    public static string DueLine(AppDatabase db, string token)
    {
        var r = Read(db, token);
        var w = Shows(r) ? r.Task : null;
        if (w == null) return "";
        var late = r.Status == Status.Open && w.DueDate.HasValue && w.DueDate.Value.Date < DateTime.Today
            ? " (overdue by " + MyWork.LateBy(Lang.CsOf(r?.Tenant), w.DueDate.Value, DateTime.Today) + ")" : "";
        return "Due: " + D(r, w.DueDate) + late;
    }

    public static string AssigneeLine(AppDatabase db, string token)
    {
        var r = Read(db, token);
        var w = Shows(r) ? r.Task : null;
        if (w == null) return "";
        var owners = (w.CoOwnerPeople ?? new System.Collections.Generic.List<Employee>()).Where(x => x != null).Select(x => x.Name).OrderBy(n => n).ToList();
        return "Solves: " + (w.Assignee?.Name ?? "–") + (owners.Count == 0 ? "" : " · co-owners: " + string.Join(", ", owners));
    }

    public static string Message(AppDatabase db, string token, string result)
    {
        var r = Read(db, token);
        switch (r.Status)
        {
            case Status.Done:
                return result == "done"
                    ? $"Thank you, the task is done. Closed by {r.Task.ClosedBy}, {Lang.Date(false, r.Task.ClosedAt)} {r.Task.ClosedAt:H:mm}."
                    : $"The task is done already ({r.Task.ClosedBy}, {Lang.Date(false, r.Task.ClosedAt)} {r.Task.ClosedAt:H:mm}).";
            case Status.Canceled: return "The task was canceled.";
            case Status.Expired: return "The link has expired. The next daily summary brings a new one.";
            case Status.Open:
                return result == "note"
                    ? "Thank you, the note is saved and the project leader sees it in the Inbox."
                    : "";
            default: return "This link is not valid. Open the newest daily summary, or sign in to Makej.";
        }
    }

    public static bool IsError(AppDatabase db, string token)
    {
        var s = Read(db, token).Status;
        return s == Status.Invalid || s == Status.Expired;
    }

    public static bool IsInfo(AppDatabase db, string token, string result) => !IsError(db, token) && Message(db, token, result) != "";
}
