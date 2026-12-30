namespace AppNow.Platform.Packages.Makej.ai;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

public static class TaskPreview
{
    static CultureInfo Culture => CultureInfo.GetCultureInfo("en-GB");

    public static string Subtitle(WorkItem w)
    {
        if (w == null) return "";
        var parts = new List<string>();
        if (w.Case != null) parts.Add(w.Case.Name);
        var company = w.Case?.Company ?? w.Company;
        if (company != null) parts.Add(company.Name);
        if (w.DueDate.HasValue) parts.Add("due " + MyDayAlfa.Due(w));
        parts.Add(SimpleStates.Text(w));
        return string.Join(" · ", parts);
    }

    public static string WhatToDo(WorkItem w)
    {
        if (w == null) return "";
        if (!string.IsNullOrWhiteSpace(w.Body)) return w.Body.Trim();
        var html = !string.IsNullOrWhiteSpace(w.Message) ? w.Message : w.Mail?.Message;
        return Plain(html);
    }

    public static string Original(WorkItem w)
    {
        if (w == null) return "";
        return Plain(!string.IsNullOrWhiteSpace(w.Message) ? w.Message : w.Mail?.Message);
    }

    public static string Dates(WorkItem w)
    {
        if (w == null || (!w.StartDate.HasValue && !w.DueDate.HasValue)) return "";
        string D(DateTime d) => d.ToString("d MMM yyyy", Culture);
        if (w.StartDate.HasValue && w.DueDate.HasValue) return D(w.StartDate.Value) + " – " + D(w.DueDate.Value);
        return w.DueDate.HasValue ? "due " + D(w.DueDate.Value) : "from " + D(w.StartDate.Value);
    }

    public static string People(WorkItem w)
    {
        if (w == null) return "";
        var co = (w.CoOwnerPeople ?? new List<Employee>()).Where(e => e != null && e != w.Assignee).Select(e => e.Name).ToList();
        var who = w.Assignee?.Name ?? "nobody";
        return co.Count == 0 ? who : who + " · with " + string.Join(", ", co);
    }

    public static string Plain(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var t = Regex.Replace(html, @"<(br|/p|/div|/li)\s*/?>", "\n", RegexOptions.IgnoreCase);
        t = System.Net.WebUtility.HtmlDecode(Regex.Replace(t, "<[^>]+>", " "));
        t = Regex.Replace(t, @"[ \t]+", " ");
        t = Regex.Replace(t, @"\n\s*\n+", "\n\n");
        return t.Trim();
    }

    public static string Subtitle(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return "";
        var parts = new List<string>();
        if (w.Case != null) parts.Add(w.Case.Name);
        var by = Requester(db, ctx, w);
        if (by != "") parts.Add("from " + by);
        if (w.DueDate.HasValue) parts.Add("due " + MyDayAlfa.Due(w));
        var h = SpentHours(db, ctx, w);
        if (h > 0) parts.Add("spent " + Math.Round(h, 1).ToString("0.0", Culture) + " h");
        return string.Join(" · ", parts);
    }

    public static string Requester(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return "";
        var c = Contact(db, ctx, w);
        if (c != null) return string.IsNullOrWhiteSpace(c.Email) ? c.Name : c.Name + " (" + c.Email + ")";
        var email = (w.SenderEmail ?? w.Mail?.Sender ?? "").Trim();
        if (email != "") return email;
        if (w.CreatedBy == null) return "";
        var e = db.EmployeeSet.FirstOrDefault(x => x.Account == w.CreatedBy);
        if (e == null) return "";
        var mail = e.Account?.Email ?? "";
        return string.IsNullOrWhiteSpace(mail) ? e.Name : e.Name + " (" + mail + ")";
    }

    public static decimal SpentHours(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return 0m;
        var id = w.Id;
        return Scope.Activities(db, ctx, db.ActivitySet).Where(a => a.WorkItem != null && a.WorkItem.Id == id).ToList()
            .Sum(a => a.ActivityStatus == ActivityStatus.START ? (decimal)Math.Max(0, (DateTime.Now - a.DateStart).TotalHours) : a.Hours);
    }

    public static bool CanMove(WorkItemState from, WorkItemState to)
    {
        if (from == null || to == null || from == to) return false;
        if (to == WorkItemState.IN_PROGRESS) return from == WorkItemState.OPEN || from == WorkItemState.WAITING || from == WorkItemState.DONE || from == WorkItemState.DISMISSED;
        if (to == WorkItemState.WAITING) return from == WorkItemState.IN_PROGRESS;
        if (to == WorkItemState.DONE) return from == WorkItemState.IN_PROGRESS || from == WorkItemState.WAITING;
        if (to == WorkItemState.DISMISSED) return from == WorkItemState.OPEN || from == WorkItemState.IN_PROGRESS || from == WorkItemState.WAITING;
        return false;
    }

    public static bool ShowMove(AppDatabase db, IBusinessContext ctx, WorkItem w, WorkItemState to) =>
        w != null && WorkItems.IsWork(w) && CanMove(w.State, to) && WorkItems.CanEdit(db, ctx, w);

    public static Contact Contact(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return null;
        if (w.Mail?.Contact != null && Scope.CanViewContact(db, ctx, w.Mail.Contact)) return w.Mail.Contact;

        var fromMessage = Requests.MessagesOf(db.CaseMessageSet, w).Where(m => m.SentByCustomerContact != null)
            .OrderByDescending(m => m.CreatedAt).Select(m => m.SentByCustomerContact).FirstOrDefault();
        if (fromMessage != null && Scope.CanViewContact(db, ctx, fromMessage)) return fromMessage;
        var email = (w.SenderEmail ?? w.Mail?.Sender ?? "").Trim();
        if (email == "") return null;
        return Scope.Contacts(db, ctx, db.ContactSet).FirstOrDefault(c => c.Email == email);
    }

    public static string ContactLine(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return "";
        var c = Contact(db, ctx, w);
        if (c != null)
            return string.Join(" · ", new[] { c.Name, c.Company?.Name, c.Email, c.Phone }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var email = (w.SenderEmail ?? w.Mail?.Sender ?? "").Trim();
        if (email != "") return email + " (not among the contacts)";
        return "";
    }

    public static string AssignedBy(AppDatabase db, WorkItem w)
    {
        if (w == null || w.CreatedBy == null || (w.Assignee != null && w.Assignee.Account == w.CreatedBy)) return "";
        var by = db.EmployeeSet.FirstOrDefault(e => e.Account == w.CreatedBy);
        return by == null ? "" : "Assigned by " + by.Name;
    }

    public static IQueryable<CaseMessage> Messages(AppDatabase db, WorkItem w)
    {
        if (w == null) return Enumerable.Empty<CaseMessage>().AsQueryable();

        return Requests.MessagesOf(db.CaseMessageSet, w).OrderByDescending(m => m.CreatedAt).Take(10).ToList().AsQueryable();
    }

    public static bool CanWriteCustomer(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && w.Case != null && !WorkItemInbox.IsInternal(w.Case) && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx) && TenantModules.Software(db, w);

    public static string SummaryHtml(WorkItem w)
    {
        var body = (w?.Body ?? "").Replace("\r", "");
        if (string.IsNullOrWhiteSpace(body))
            return "<p class=\"empty\">" + E("No summary.") + "</p>";
        var sb = new System.Text.StringBuilder();
        string list = null;
        var para = new List<string>();
        void FlushPara() { if (para.Count > 0) { sb.Append("<p>").Append(string.Join("<br>", para)).Append("</p>"); para.Clear(); } }
        void CloseList() { if (list != null) { sb.Append("</").Append(list).Append(">"); list = null; } }
        foreach (var raw in body.Split('\n'))
        {
            var l = raw.TrimEnd();
            var t = l.Trim();
            if (t == "") { FlushPara(); CloseList(); continue; }
            var h = Regex.Match(t, @"^(#{1,6})\s+(.*)$");
            if (h.Success)
            {
                FlushPara(); CloseList();
                var level = Math.Min(4, h.Groups[1].Value.Length + 2);
                sb.Append("<h").Append(level).Append(">").Append(Inline(h.Groups[2].Value)).Append("</h").Append(level).Append(">");
                continue;
            }
            var bullet = Regex.Match(t, @"^[-*+]\s+(.*)$");
            var number = Regex.Match(t, @"^\d+[.)]\s+(.*)$");
            if (bullet.Success || number.Success)
            {
                FlushPara();
                var kind = bullet.Success ? "ul" : "ol";
                if (list != kind) { CloseList(); sb.Append("<").Append(kind).Append(">"); list = kind; }
                sb.Append("<li>").Append(Inline((bullet.Success ? bullet : number).Groups[1].Value)).Append("</li>");
                continue;
            }
            CloseList();
            para.Add(Inline(t));
        }
        FlushPara(); CloseList();
        return sb.ToString();
    }

    public const string SummaryCss = "html,body{margin:0;font:inherit;color:inherit;background:transparent}" +
        "p{margin:0 0 .6em}h3,h4,h5,h6{margin:.8em 0 .3em;font-size:1em;font-weight:600}h3:first-child,h4:first-child{margin-top:0}" +
        "ul,ol{margin:0 0 .6em;padding-left:1.3em}li{margin:.15em 0}code{font-family:ui-monospace,Menlo,monospace;font-size:.92em}" +
        "a{color:inherit;text-decoration:underline}.empty{opacity:.6;font-style:italic}";

    static string E(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");

    static string Inline(string text)
    {
        var codes = new List<string>();
        var s = Regex.Replace(text ?? "", @"`([^`]+)`", m => { codes.Add(m.Groups[1].Value); return "\u0001" + (codes.Count - 1) + "\u0002"; });
        var links = new List<(string Text, string Url)>();
        s = Regex.Replace(s, @"\[([^\]]+)\]\((https://[^\s)]+)\)", m => { links.Add((m.Groups[1].Value, m.Groups[2].Value)); return "\u0003" + (links.Count - 1) + "\u0004"; });
        s = E(s);
        s = Regex.Replace(s, @"\*\*(.+?)\*\*", "<strong>$1</strong>");
        s = Regex.Replace(s, @"__(.+?)__", "<strong>$1</strong>");
        s = Regex.Replace(s, @"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", "<em>$1</em>");
        s = Regex.Replace(s, @"(?<![\w_])_(?!\s)(.+?)(?<!\s)_(?![\w_])", "<em>$1</em>");
        s = Regex.Replace(s, "\u0003(\\d+)\u0004", m => { var k = links[int.Parse(m.Groups[1].Value)]; return "<a href=\"" + E(k.Url) + "\" target=\"_blank\" rel=\"noopener noreferrer\">" + E(k.Text) + "</a>"; });
        s = Regex.Replace(s, "\u0001(\\d+)\u0002", m => "<code>" + E(codes[int.Parse(m.Groups[1].Value)]) + "</code>");
        return s;
    }

    public static IQueryable<Activity> Logs(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w?.Case == null) return Enumerable.Empty<Activity>().AsQueryable();
        var id = w.Id;
        return Scope.ProjectActivities(db, ctx, db.ActivitySet, w.Case).Where(a => a.WorkItem != null && a.WorkItem.Id == id);
    }

    public static bool HasMessages(AppDatabase db, WorkItem w) => w != null && (w.Mail != null || Messages(db, w).Any());

    public static string MessageFrom(CaseMessage m) =>
        m == null ? "" : m.SentByCustomerContact?.Name ?? m.SentByEmployee?.Name ?? m.SentBy ?? "";

    public static string MessageText(CaseMessage m)
    {
        var t = Plain(m?.Body);
        return t.Length > 400 ? t.Substring(0, 400).TrimEnd() + "…" : t;
    }

    public static IQueryable<Attachment> Attachments(AppDatabase db, WorkItem w)
    {
        if (w == null) return Enumerable.Empty<Attachment>().AsQueryable();
        var id = w.Id;
        return db.AttachmentSet.Where(a => a.WorkItem != null && a.WorkItem.Id == id).ToList().AsQueryable();
    }

    public static string Spent(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null) return "";
        var id = w.Id;
        var logs = Scope.Activities(db, ctx, db.ActivitySet).Where(a => a.WorkItem != null && a.WorkItem.Id == id).ToList();
        if (logs.Count == 0) return "";
        decimal H(Activity a) => a.ActivityStatus == ActivityStatus.START ? (decimal)Math.Max(0, (DateTime.Now - a.DateStart).TotalHours) : a.Hours;
        string F(decimal h) => Math.Round(h, 1).ToString("0.0", Culture) + " h";
        var people = logs.GroupBy(a => a.Employee?.Name ?? "").OrderByDescending(g => g.Sum(H)).Select(g => (g.Key == "" ? "?" : g.Key) + " " + F(g.Sum(H)));
        return F(logs.Sum(H)) + " · " + string.Join(", ", people);
    }

    static List<CaseMessage> TeamNotes(AppDatabase db, Case c, WorkItem w)
    {
        if (c == null && w == null) return new List<CaseMessage>();
        var internalType = MessageType.INTERNAL;
        if (w != null)
        {
            var wid = w.Id;
            return db.CaseMessageSet.Where(m => m.Type == internalType && m.WorkItem != null && m.WorkItem.Id == wid)
                .OrderByDescending(m => m.CreatedAt).Take(5).ToList();
        }
        var cid = c.Id;
        return db.CaseMessageSet.Where(m => m.Type == internalType && m.Case.Id == cid)
            .OrderByDescending(m => m.CreatedAt).Take(5).ToList();
    }

    public static string TeamNoteLine(AppDatabase db, Case c, WorkItem w, int i)
    {
        var notes = TeamNotes(db, c, w);
        if (i >= notes.Count) return "";
        var m = notes[i];
        var who = m.SentByEmployee?.Name ?? m.SentBy ?? "";
        var text = Plain(m.Body);
        if (text.Length > 300) text = text.Substring(0, 300).TrimEnd() + "…";
        return (who == "" ? "" : who + " · ") + m.CreatedAt.ToString("d. M. H:mm", Culture) + ": " + text;
    }

    public static bool HasTeamNotes(AppDatabase db, Case c, WorkItem w) => TeamNotes(db, c, w).Count > 0;

    public static bool CanAddTeamNote(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && Scope.CanView(db, ctx, c) && Access.CanWrite(db, ctx) && !Access.IsExternal(db, ctx);

    public static string Notes(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        var t = PersonalNotes.TextOn(db, ctx, w);
        return string.IsNullOrWhiteSpace(t) ? "No private note yet." : t;
    }
}
