namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

public static class TaskGrid
{
    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string L(string en, string cs) => Lang.L(en, cs);
    static string Rel(string url) => string.IsNullOrEmpty(url) ? "" : (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.PathAndQuery : url);
    static CultureInfo Culture => CultureInfo.GetCultureInfo("en-GB");

    public const string MyDay = "myday", Tasks = "tasks";
    public const int MaxRows = 300;

    public sealed class View
    {
        public string Page = Tasks;
        public string Who = "all";
        public bool Star, Done;
        public Guid? Tag, Project, Person;
        public string Order = "";
        public string Open = "";

        public static View Parse(string text, string page)
        {
            var v = new View { Page = page == MyDay ? MyDay : Tasks, Who = page == MyDay ? "mine" : "all" };
            foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                if (kv.Length != 2) continue;
                var val = kv[1].Trim();
                switch (kv[0].Trim())
                {
                    case "w": if (val == "mine" || val == "watch" || val == "all") v.Who = val; break;
                    case "s": v.Star = val == "1"; break;
                    case "d": v.Done = val == "1"; break;
                    case "t": v.Tag = Guid.TryParse(val, out var t) ? t : null; break;
                    case "p": v.Project = Guid.TryParse(val, out var p) ? p : null; break;
                    case "a": v.Person = Guid.TryParse(val, out var a) ? a : null; break;
                    case "o": if (val == "tag" || val == "project") v.Order = val; break;
                    case "m": if (val == "a" || val == "p" || val == "t" || val == "o") v.Open = val; break;
                }
            }
            return v;
        }

        public View With(Action<View> change)
        {
            var c = (View)MemberwiseClone();
            c.Open = "";
            change(c);
            return c;
        }

        public override string ToString()
        {
            var parts = new List<string> { "w=" + Who };
            if (Star) parts.Add("s=1");
            if (Done) parts.Add("d=1");
            if (Tag.HasValue) parts.Add("t=" + Tag.Value.ToString("N"));
            if (Project.HasValue) parts.Add("p=" + Project.Value.ToString("N"));
            if (Person.HasValue) parts.Add("a=" + Person.Value.ToString("N"));
            if (Order != "") parts.Add("o=" + Order);
            if (Open != "") parts.Add("m=" + Open);
            return string.Join(";", parts);
        }

        public bool Filtered => Star || Tag.HasValue || Project.HasValue || Person.HasValue;
    }

    public static string Url(View v) => OnlyTaskView(Rel(v.Page == MyDay
        ? App.Urls.Pages.Inbox.Generate(new InboxModel { TaskView = v.ToString() })
        : App.Urls.Pages.Task_list.Generate(new Task_listModel { TaskView = v.ToString() })));

    public static string WithoutEmptyFilters(string url)
    {
        if (string.IsNullOrEmpty(url)) return url;
        var q = url.IndexOf('?');
        if (q < 0) return url;
        var keep = url.Substring(q + 1).Split('&').Where(x =>
        {
            var eq = x.IndexOf('=');
            var v = eq < 0 ? "" : Uri.UnescapeDataString(x.Substring(eq + 1).Replace("+", " ")).Trim();
            if (v == "" || v == "[]" || v == "null" || v == "{}") return false;
            return !(v.StartsWith("{") && !v.Any(char.IsDigit));
        }).ToList();
        return url.Substring(0, q) + (keep.Count == 0 ? "" : "?" + string.Join("&", keep));
    }

    static string OnlyTaskView(string url)
    {
        var q = url.IndexOf('?');
        if (q < 0) return url;
        var keep = url.Substring(q + 1).Split('&').Where(x => x.StartsWith("TaskView=", StringComparison.Ordinal)).ToList();
        return url.Substring(0, q) + (keep.Count == 0 ? "" : "?" + string.Join("&", keep));
    }

    sealed class Data
    {
        public Employee Me;
        public bool ShowMyDue, ShowProgress, Plan;

        public bool ManyProjects;
        public List<WorkItem> Rows = new List<WorkItem>();
        public int Total;
        public Dictionary<Guid, WorkItemPersonal> Personal = new Dictionary<Guid, WorkItemPersonal>();
        public Dictionary<Guid, string> Notes = new Dictionary<Guid, string>();
        public List<PersonalTag> Tags = new List<PersonalTag>();
        public List<(Guid Id, string Name)> Projects = new List<(Guid, string)>();
        public List<(Guid Id, string Name)> People = new List<(Guid, string)>();
    }

    static bool IsMineTask(WorkItem w, BusinessUser user) =>
        (w.Assignee != null && w.Assignee.Account == user) || (w.CoOwnerPeople != null && w.CoOwnerPeople.Any(e => e != null && e.Account == user));

    static Data Load(AppDatabase db, IBusinessContext ctx, View v)
    {
        var d = new Data { Me = PersonalTasks.Me(db, ctx) };

        d.ShowMyDue = true;
        d.ShowProgress = true;
        d.Plan = TenantModules.OnCurrent(db, ctx, TenantModule.Plan);
        d.ManyProjects = Scope.Projects(db, ctx, db.CaseSet).ToList().Count(c => MeetingCases.IsOpen(c)) > 1;

        if (d.Me != null)
        {
            var eid = d.Me.Id;
            d.Personal = db.WorkItemPersonalSet.Where(p => p.Employee.Id == eid && p.WorkItem != null).ToList()
                .GroupBy(p => p.WorkItem.Id).ToDictionary(g => g.Key, g => g.First());
            d.Notes = d.Personal.ToDictionary(x => x.Key, x => x.Value.MyNote ?? "");
            d.Tags = PersonalTasks.MyTags(db, ctx);
        }

        var q = WorkItems.Visible(db, ctx, db.WorkItemSet);
        if (!v.Done) q = WorkItems.OpenWork(q);
        else { var since = DateTime.Today.AddDays(-60); q = q.Where(w => w.ClosedAt == null || w.ClosedAt >= since); }
        var all = q.ToList();

        var user = ctx.User;
        var led = MyWork.Led(db, ctx).ToHashSet();
        bool Marked(WorkItem w) => d.Personal.TryGetValue(w.Id, out var p) && PersonalTasks.Marked(p);
        IEnumerable<WorkItem> rows = v.Who switch
        {
            "mine" => all.Where(w => IsMineTask(w, user)),
            "watch" => all.Where(w => !IsMineTask(w, user) && ((w.Case != null && led.Contains(w.Case.Id)) || Marked(w))),
            _ => all,
        };
        rows = rows.ToList();

        d.Projects = rows.Where(w => w.Case != null).GroupBy(w => w.Case.Id).Select(g => (g.Key, g.First().Case.Name ?? "")).OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
        d.People = rows.Where(w => w.Assignee != null).GroupBy(w => w.Assignee.Id).Select(g => (g.Key, g.First().Assignee.Name ?? "")).OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();

        if (v.Star) rows = rows.Where(w => d.Personal.TryGetValue(w.Id, out var p) && p.Star);
        if (v.Tag.HasValue) { var t = v.Tag.Value; rows = rows.Where(w => d.Personal.TryGetValue(w.Id, out var p) && p.Tags.Any(x => x.Id == t)); }
        if (v.Project.HasValue) { var p = v.Project.Value; rows = rows.Where(w => w.Case != null && w.Case.Id == p); }
        if (v.Person.HasValue) { var a = v.Person.Value; rows = rows.Where(w => w.Assignee != null && w.Assignee.Id == a); }

        bool Starred(WorkItem w) => d.Personal.TryGetValue(w.Id, out var p) && p.Star;
        var ordered = rows.OrderBy(w => WorkItems.IsOpen(w) ? 0 : 1);
        var list = ordered.ThenBy(w => Starred(w) ? 0 : 1)
            .ThenBy(w => w.DueDate ?? DateTime.MaxValue)
            .ThenBy(w => ActionList.CodeSort(w)).ToList();
        d.Total = list.Count;
        d.Rows = list.Take(MaxRows).ToList();

        return d;
    }

    public static (int Open, int Late) MyCounts(AppDatabase db, IBusinessContext ctx)
    {
        var user = ctx.User;
        var today = DateTime.Today;
        var mine = WorkItems.OpenWork(WorkItems.Visible(db, ctx, db.WorkItemSet)).ToList().Where(w => IsMineTask(w, user)).ToList();
        return (mine.Count, mine.Count(w => w.DueDate.HasValue && w.DueDate.Value.Date < today));
    }

    public static string Render(AppDatabase db, IBusinessContext ctx, string viewText, string page)
    {
        var sb = new StringBuilder("<div class=\"tg tg-page\">");
        Append(sb, db, ctx, viewText, page, true);
        sb.Append("</div>");
        return sb.ToString();
    }

    public static void Append(StringBuilder sb, AppDatabase db, IBusinessContext ctx, string viewText, string page, bool standalone)
    {
        var v = View.Parse(viewText, page);
        var d = Load(db, ctx, v);
        var back = Url(v);
        if (!standalone)
        {
            sb.Append("<section class=\"md-sec tasks\"><h2 class=\"md-h\"><span>").Append(E("My tasks")).Append("</span>");
            if (d.Total > 0) sb.Append("<span class=\"md-count\">").Append(d.Total).Append("</span>");
            sb.Append("</h2><div class=\"tg\">");
        }
        Filters(sb, v, d);
        Table(sb, db, ctx, v, d, back);
        if (!standalone) sb.Append("</div></section>");
    }

    static string Chip(View v, string text, bool on, string cls = "") =>
        "<a class=\"tg-f" + (on ? " on" : "") + (cls == "" ? "" : " " + cls) + "\" href=\"" + E(Url(v)) + "\">" + text + "</a>";

    static void Menu(StringBuilder sb, StringBuilder opts, View v, string key, string label, string current, IEnumerable<(string Text, string Url, bool On)> items)
    {
        var list = items.ToList();
        if (list.Count == 0) return;
        var open = v.Open == key;
        sb.Append("<a class=\"tg-f").Append(current != null ? " on" : "").Append(open ? " open" : "").Append("\" href=\"")
          .Append(E(Url(open ? v.With(x => { }) : v.With(x => x.Open = key)))).Append("\">")
          .Append(E(current ?? label)).Append(open ? " ▴" : " ▾").Append("</a>");
        if (!open) return;
        opts.Append("<div class=\"tg-opts\">");
        foreach (var i in list)
            opts.Append("<a class=\"tg-opt").Append(i.On ? " on" : "").Append("\" href=\"").Append(E(i.Url)).Append("\">").Append(i.Text).Append("</a>");
        opts.Append("</div>");
    }

    static void Filters(StringBuilder sb, View v, Data d)
    {
        sb.Append("<div class=\"tg-bar\"><span class=\"tg-seg\">")
          .Append(Chip(v.With(x => x.Who = "mine"), E("Mine"), v.Who == "mine"))
          .Append(Chip(v.With(x => x.Who = "watch"), E("Watching"), v.Who == "watch"))
          .Append(Chip(v.With(x => x.Who = "all"), E("All"), v.Who == "all"))
          .Append("</span>")
          .Append(Chip(v.With(x => x.Star = !x.Star), "★ " + E("only starred"), v.Star, "star"))
          .Append(Chip(v.With(x => x.Done = !x.Done), E("with done"), v.Done));

        var opts = new StringBuilder();
        string Name(List<(Guid Id, string Name)> l, Guid? id) => id.HasValue ? l.Where(x => x.Id == id.Value).Select(x => x.Name).FirstOrDefault() ?? "?" : null;

        Menu(sb, opts, v, "a", "Assignee", Name(d.People, v.Person),
            new[] { (E("Any assignee"), Url(v.With(x => x.Person = null)), !v.Person.HasValue) }
            .Concat(d.People.Select(p => (E(p.Name), Url(v.With(x => x.Person = p.Id)), v.Person == p.Id))));
        if (d.Tags.Count > 0)
            Menu(sb, opts, v, "t", "My tag", v.Tag.HasValue ? d.Tags.Where(t => t.Id == v.Tag.Value).Select(t => t.Name).FirstOrDefault() ?? "?" : null,
                new[] { (E("Any tag"), Url(v.With(x => x.Tag = null)), !v.Tag.HasValue) }
                .Concat(d.Tags.Select(t => (TagChip(t), Url(v.With(x => x.Tag = t.Id)), v.Tag == t.Id))));

        if (v.Filtered)
            sb.Append("<a class=\"tg-clear\" href=\"").Append(E(Url(new View { Page = v.Page, Who = v.Who, Done = v.Done, Order = v.Order }))).Append("\">")
              .Append(E("Clear filters")).Append("</a>");

        sb.Append("</div>");
        sb.Append(opts);
    }

    static string TagChip(PersonalTag t) =>
        "<span class=\"tg-tag tc-" + E((t.Color?.Code ?? "GREY").ToLowerInvariant()) + "\">" + E(t.Name) + "</span>";

    static string Short(string text, int max)
    {
        var t = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        while (t.Contains("  ")) t = t.Replace("  ", " ");
        return t.Length <= max ? t : t.Substring(0, max).TrimEnd() + "…";
    }

    static string DateText(DateTime d) => d.ToString("d MMM", Culture);

    static string PctClass(int pct) => pct <= 0 ? "k0" : pct <= 25 ? "k1" : pct <= 75 ? "k2" : "k3";

    static string StateColour(WorkItem w, string state, int pct, bool byProgress) =>
        byProgress ? (pct <= 0 ? "" : pct <= 25 ? "c-red" : pct <= 75 ? "c-orange" : "c-green")
            : state == SimpleStates.Running ? "c-blue" : state == SimpleStates.Done ? "c-green" : "";

    static string Cell(string url, string inner, string title, string cls) =>
        url == null ? "<span class=\"tg-v " + cls + "\"" + (string.IsNullOrEmpty(title) ? "" : " title=\"" + E(title) + "\"") + ">" + inner + "</span>"
            : "<a class=\"tg-v tg-ed " + cls + "\" href=\"" + E(Rel(url)) + "\"" + (string.IsNullOrEmpty(title) ? "" : " title=\"" + E(title) + "\"") + ">" + inner + "</a>";

    static void Table(StringBuilder sb, AppDatabase db, IBusinessContext ctx, View v, Data d, string back)
    {
        if (d.Rows.Count == 0)
        {
            sb.Append("<p class=\"tg-empty\">").Append(E(v.Filtered ? "No task matches the filter."
                : v.Who == "mine" ? "You have no open task." : "No task here.")).Append("</p>");
            return;
        }
        var today = DateTime.Today;

        var head = new List<(string Text, string Cls)> { ("★", "c-star"), ("Task", "c-task") };
        if (d.ManyProjects) head.Add(("Project", "c-proj"));
        if (d.ShowMyDue) head.Add(("My due", "c-my"));
        head.Add(("Due", "c-due"));
        if (d.ShowProgress) head.Add(("% done", "c-pct"));
        head.Add(("State", "c-state"));
        head.Add(("My tags", "c-tags"));
        head.Add(("My note", "c-note"));
        head.Add(("Assignee", "c-who"));

        sb.Append("<div class=\"tg-wrap\"><table class=\"tg-t\"><thead><tr>");
        foreach (var h in head) sb.Append("<th class=\"").Append(h.Cls).Append("\">").Append(E(h.Text)).Append("</th>");
        sb.Append("</tr></thead><tbody>");

        foreach (var w in d.Rows)
        {
            d.Personal.TryGetValue(w.Id, out var p);
            var star = p?.Star == true;
            var open = WorkItems.IsOpen(w);
            var late = open && w.DueDate.HasValue && w.DueDate.Value.Date < today;
            var canMark = d.Me != null && PersonalTasks.CanMark(db, ctx, w);
            var canEdit = WorkItems.IsWork(w) && (WorkItems.CanUpdate(db, ctx, w) || (Access.Can(ctx, db, Permission.PlanWrite) && Scope.CanView(db, ctx, w)));
            var canProgress = PersonalTasks.CanSetProgress(db, ctx, w);

            sb.Append("<tr class=\"").Append(star ? "star " : "").Append(open ? "" : "closed ").Append(late ? "late" : "").Append("\">");

            var starUrl = canMark ? App.Urls.Pages.ToggleTaskStar.GenerateModal(new ToggleTaskStarModel { Task = w, Back = back }) : null;
            sb.Append("<td class=\"c-star\">").Append(Cell(starUrl, star ? "★" : "☆", star ? "My important - click to remove" : "Mark as my important", "tg-star" + (star ? " on" : ""))).Append("</td>");

            sb.Append("<td class=\"c-task\"><a class=\"tg-title\" href=\"").Append(E(Rel(App.Urls.Pages.Work_item_detail.Generate(w)))).Append("\">")
              .Append(E(((w.Code ?? "") + " " + (w.Name ?? "")).Trim())).Append("</a>");
            sb.Append("</td>");

            if (d.ManyProjects)
            {
                sb.Append("<td class=\"c-proj\">");
                if (w.Case != null)
                    sb.Append("<a class=\"tg-in\" href=\"").Append(E(Rel(App.Urls.Pages.Case_detail.Generate(w.Case)))).Append("\">").Append(E(w.Case.Name)).Append("</a>");
                sb.Append("</td>");
            }

            if (d.ShowMyDue)
            {
                var my = p?.MyDueDate;
                var myUrl = canMark ? App.Urls.Pages.SetMyDueDate.GenerateModal(new SetMyDueDateModel { Task = w, MyDueDate = my, Back = back }) : null;
                var myLate = my.HasValue && open && my.Value.Date < today;
                sb.Append("<td class=\"c-my\">").Append(Cell(myUrl, my.HasValue ? E(DateText(my.Value)) : "<span class=\"tg-add\">+</span>", "My own due date (only for me)", myLate ? "bad" : "")).Append("</td>");
            }

            var dueText = w.DueDate.HasValue ? E(DateText(w.DueDate.Value)) : "";
            var dueUrl = d.Plan && canEdit && open ? App.Urls.Pages.ShiftWorkItem.GenerateModal(new ShiftWorkItemModel { Task = w, Back = back }) : null;
            sb.Append("<td class=\"c-due\">").Append(Cell(dueUrl, dueText, w.Milestone != null ? "Held by the milestone " + w.Milestone.Name : "Shift the due date", late ? "bad" : "")).Append("</td>");

            var pct = (int)Math.Max(0, Math.Min(100, w.State == WorkItemState.DONE ? 100 : w.Progress));
            if (d.ShowProgress)
            {
                var pctUrl = canProgress ? App.Urls.Pages.SetTaskProgress.GenerateModal(new SetTaskProgressModel { Task = w, Progress = pct, Back = back }) : null;
                sb.Append("<td class=\"c-pct\">").Append(Cell(pctUrl, "<span class=\"tg-pct\">" + pct + " %</span><span class=\"tg-bar-b\"><span class=\"tg-bar-f p" + (pct / 10 * 10) + " " + PctClass(pct) + "\"></span></span>", "% done", "")).Append("</td>");
            }

            var state = SimpleStates.Of(w);
            var stateUrl = canEdit ? App.Urls.Pages.SetWorkItemState.GenerateModal(new SetWorkItemStateModel { Task = w, State = w.State, Back = back }) : null;
            sb.Append("<td class=\"c-state\">").Append(Cell(stateUrl, "<span class=\"tg-chip " + StateColour(w, state, pct, d.ShowProgress) + "\">" + E(SimpleStates.Label(state)) + "</span>", "Change the state", "")).Append("</td>");

            var tags = p == null ? new List<PersonalTag>() : p.Tags.OrderBy(t => t.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ToList();
            var tagsUrl = !canMark ? null : p != null ? App.Urls.Pages.Task_tags_on_My_day.GenerateModal(p) : App.Urls.Pages.AddTaskTag.GenerateModal(new AddTaskTagModel { Task = w, Back = back });
            var chips = string.Concat(tags.Select(TagChip));
            sb.Append("<td class=\"c-tags\">").Append(Cell(tagsUrl, "<span class=\"tg-tags\">" + (chips == "" && tagsUrl != null ? "<span class=\"tg-add\">+</span>" : chips) + "</span>",
                "My tags (only for me)", "")).Append("</td>");

            d.Notes.TryGetValue(w.Id, out var note);
            var noteUrl = canMark ? App.Urls.Pages.SaveTaskNote.GenerateModal(new SaveTaskNoteModel { Task = w, Text = note ?? "", Back = back }) : null;
            sb.Append("<td class=\"c-note\">").Append(Cell(noteUrl, string.IsNullOrWhiteSpace(note) ? "<span class=\"tg-add\">+</span>" : E(Short(note, 70)), string.IsNullOrWhiteSpace(note) ? "My note (only for me)" : note, "tg-txt")).Append("</td>");

            var whoUrl = WorkItems.IsWork(w) && WorkItems.CanUpdate(db, ctx, w) ? App.Urls.Pages.SetTaskAssignee.GenerateModal(new SetTaskAssigneeModel { Task = w, Assignee = w.Assignee, Back = back }) : null;
            sb.Append("<td class=\"c-who\">").Append(Cell(whoUrl, E(w.Assignee?.Name ?? ""), WorkItems.Responsible(w), "tg-who")).Append("</td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table></div>");
        if (d.Total > d.Rows.Count)
            sb.Append("<p class=\"tg-more\">").Append(E($"The first {d.Rows.Count} of {d.Total} tasks - narrow the filter.")).Append("</p>");
    }

    public const string Css = @"
.tg{--tg-ink:var(--jv-surface-primary-primaryText,#1d2433);--tg-muted:var(--jv-surface-primary-secondaryText,#5b6475);--tg-line:var(--jv-component-datagrid-row-borderColor,#eef0f3);--tg-card:var(--jv-component-layout-surface-background,#ffffff);--tg-soft:var(--jv-color-secondary-main,#f2f4f7);--tg-hover:var(--jv-component-datagrid-row-hoverBackground,#f6f8fb);--tg-pri:var(--jv-color-primary-main,#c2410c);--tg-bad:var(--jv-color-danger-main,#e5484d);--tg-radius:var(--jv-component-layout-borderRadius,.75rem);--tg-small:calc(var(--jv-component-datagrid-fontSize,.875rem) * .86);container-type:inline-size;font-size:var(--jv-component-datagrid-fontSize,.875rem);color:var(--tg-ink)}
.tg a{color:inherit;text-decoration:none}
.tg-page{margin-top:-12px}
.tg-bar{display:flex;flex-wrap:wrap;align-items:center;gap:6px 8px;margin:0 0 8px}
.tg-seg{display:inline-flex;border-radius:999px;background:var(--tg-soft);padding:2px}
.tg-seg .tg-f{border:0;background:transparent}
.tg-seg .tg-f.on{background:var(--tg-card);box-shadow:0 1px 2px rgb(16 24 40 / .12)}
.tg .tg-f{display:inline-flex;align-items:center;gap:4px;padding:3px 12px;border-radius:999px;border:1px solid var(--tg-line);background:var(--tg-card);color:var(--tg-muted);font-size:var(--tg-small);line-height:1.5;cursor:pointer;white-space:nowrap;list-style:none}
.tg .tg-f.on{color:var(--tg-ink);font-weight:500;border-color:var(--tg-muted)}
.tg .tg-f.star.on{color:#b7791f;border-color:#e9a23b}
.tg .tg-f.open{background:var(--tg-soft);color:var(--tg-ink)}
.tg-opts{display:flex;flex-wrap:wrap;gap:4px 6px;margin:-2px 0 10px;padding:8px;border-radius:10px;background:var(--tg-soft)}
.tg .tg-opt{display:inline-flex;align-items:center;padding:3px 10px;border-radius:999px;background:var(--tg-card);font-size:var(--tg-small);white-space:nowrap}
.tg .tg-opt.on{font-weight:600;box-shadow:inset 0 0 0 1px var(--tg-ink)}
.tg .tg-clear{font-size:var(--tg-small);color:var(--tg-pri)}
.tg-n{margin-left:auto;font-size:var(--tg-small);color:var(--tg-muted)}
.tg-wrap{overflow-x:auto;border-radius:var(--tg-radius);background:var(--tg-card);box-shadow:var(--jv-component-layout-surface-boxShadow,0 1px 3px 0 rgb(16 24 40 / .06))}
.tg-t{width:100%;border-collapse:collapse}
.tg-t th{position:sticky;top:0;text-align:left;font-weight:normal;font-size:var(--tg-small);color:var(--tg-muted);padding:8px 8px;border-bottom:1px solid var(--tg-line);background:var(--tg-card);white-space:nowrap}
.tg-t td{padding:4px 8px;border-top:1px solid var(--tg-line);vertical-align:middle}
.tg-t tbody tr:first-child td{border-top:0}
.tg-t tr.star td.c-task{background:var(--jv-color-info-lightest,#e3f0fc)}
.tg-t tr.closed .tg-title{color:var(--tg-muted);text-decoration:line-through}
.tg-t .c-star{width:28px;text-align:center;padding-right:0}
.tg-t .c-task{min-width:260px}
.tg-t .c-proj{min-width:120px}.tg-t .c-proj a{color:inherit;text-decoration:none}.tg-t .c-proj a:hover{text-decoration:underline}
.tg-t .c-state,.tg-t .c-pct,.tg-t .c-my,.tg-t .c-due{white-space:nowrap}
.tg-t .c-tags{min-width:130px}
.tg-tags{display:flex;flex-wrap:wrap;align-items:center;gap:3px}
.tg .tg-tagl{display:inline-flex;border-radius:5px}
.tg .tg-plus{padding:2px 6px}
.tg-t .c-note{min-width:140px;max-width:240px}
.tg-t .c-who{white-space:nowrap}
.tg .tg-v{display:inline-flex;align-items:center;flex-wrap:nowrap;gap:4px;min-height:28px;padding:2px 6px;margin:0 -6px;border-radius:6px;}
.tg a.tg-ed{cursor:pointer}
.tg .tg-v.tg-txt{display:block;line-height:1.4;padding-top:5px;padding-bottom:5px;overflow-wrap:anywhere}
.tg .tg-v.bad{color:var(--tg-bad);font-weight:500}
.tg .tg-v small{color:var(--tg-muted);font-size:var(--tg-small);font-weight:normal}
.tg .tg-star{justify-content:center;font-size:18px;line-height:1;color:#b9b9b2;margin:0}
.tg .tg-star.on{color:#e9a23b}
.tg .tg-title{display:block;line-height:1.35}
.tg .tg-sub{display:block;font-size:var(--tg-small);color:var(--tg-muted);line-height:1.35}
.tg-chip{display:inline-block;white-space:nowrap;font-size:var(--tg-small);line-height:1.6;padding:0 8px;border-radius:999px;background:var(--tg-soft);color:var(--tg-muted)}
.tg-chip.c-blue{color:var(--jv-color-info-darkest,#0b5cad);background:var(--jv-color-info-lightest,#e3f0fc)}
.tg-chip.c-orange{color:var(--jv-color-warning-darkest,#8a4b00);background:var(--jv-color-warning-lightest,#fdf0d9)}
.tg-chip.c-green{color:var(--jv-color-success-darkest,#1f6e35);background:var(--jv-color-success-lightest,#e2f5e6)}
.tg-chip.c-red{color:var(--jv-color-danger-darkest,#a3191e);background:var(--jv-color-danger-lightest,#fde2e1)}
.tg-pct{min-width:38px;text-align:right}
.tg-bar-b{display:inline-block;width:44px;height:6px;border-radius:3px;background:var(--tg-soft);overflow:hidden}
.tg-bar-f{display:block;height:100%;background:var(--jv-color-success-main,#30a46c);width:0}
.tg-bar-f.k1{background:var(--jv-color-danger-main,#e5484d)}.tg-bar-f.k2{background:var(--jv-color-warning-main,#f5a524)}.tg-bar-f.k3{background:var(--jv-color-success-main,#30a46c)}.tg-bar-f.k4{background:var(--jv-color-success-darkest,#1f6e35)}
.tg-bar-f.p10{width:10%}.tg-bar-f.p20{width:20%}.tg-bar-f.p30{width:30%}.tg-bar-f.p40{width:40%}.tg-bar-f.p50{width:50%}.tg-bar-f.p60{width:60%}.tg-bar-f.p70{width:70%}.tg-bar-f.p80{width:80%}.tg-bar-f.p90{width:90%}.tg-bar-f.p100{width:100%}
.tg-add{color:var(--tg-muted);opacity:.6;font-size:16px;line-height:1}
.tg-none{color:var(--tg-muted);opacity:.6;font-size:var(--tg-small)}
.tg-tag{display:inline-block;white-space:nowrap;font-size:var(--tg-small);line-height:1.5;padding:0 7px;border-radius:5px;background:#eef0f3;color:#3b4250}
.tg-tag.tc-red{background:#fde2e1;color:#a3191e}.tg-tag.tc-orange{background:#fde8d4;color:#9a3d06}.tg-tag.tc-yellow{background:#fbf1c7;color:#7a5a00}
.tg-tag.tc-green{background:#dcf3e2;color:#1f6e35}.tg-tag.tc-blue{background:#dfeafd;color:#1d4ed8}.tg-tag.tc-purple{background:#ece3fc;color:#6d28d9}.tg-tag.tc-pink{background:#fce1ef;color:#a3185d}
.tg-empty,.tg-more{margin:8px 4px;color:var(--tg-muted)}
.tg .tg-i{display:inline-block;width:14px;height:14px;flex:none;background-color:currentColor;opacity:.7;-webkit-mask-repeat:no-repeat;mask-repeat:no-repeat;-webkit-mask-size:14px 14px;mask-size:14px 14px}
.tg .i-lock{-webkit-mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%3E%3Cpath%20d='M5%2013a2%202%200%200%201%202%20-2h10a2%202%200%200%201%202%202v6a2%202%200%200%201%20-2%202h-10a2%202%200%200%201%20-2%20-2v-6z'/%3E%3Cpath%20d='M11%2016a1%201%200%201%200%202%200a1%201%200%200%200%20-2%200'/%3E%3Cpath%20d='M8%2011v-4a4%204%200%201%201%208%200v4'/%3E%3C/svg%3E"");mask-image:url(""data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'%20viewBox='0%200%2024%2024'%20fill='none'%20stroke='black'%20stroke-width='2'%20stroke-linecap='round'%20stroke-linejoin='round'%3E%3Cpath%20d='M5%2013a2%202%200%200%201%202%20-2h10a2%202%200%200%201%202%202v6a2%202%200%200%201%20-2%202h-10a2%202%200%200%201%20-2%20-2v-6z'/%3E%3Cpath%20d='M11%2016a1%201%200%201%200%202%200a1%201%200%200%200%20-2%200'/%3E%3Cpath%20d='M8%2011v-4a4%204%200%201%201%208%200v4'/%3E%3C/svg%3E"")}
@container (max-width:720px){
.tg-wrap{background:transparent;box-shadow:none;overflow:visible}
.tg-t,.tg-t tbody{display:block}
.tg-t thead{display:none}
.tg-t tr{display:grid;grid-template-columns:28px minmax(0,1fr) auto;gap:2px 8px;padding:8px 12px;margin-bottom:8px;border-radius:var(--tg-radius);background:var(--tg-card);box-shadow:var(--jv-component-layout-surface-boxShadow,0 1px 3px 0 rgb(16 24 40 / .06))}
.tg-t td{display:block;border:0;padding:0;max-width:none;min-width:0}
.tg-t .c-star{grid-row:1 / span 2}
.tg-t .c-task{grid-column:2;min-width:0}
.tg-t .c-state{grid-column:3;grid-row:1}
.tg-t .c-pct,.tg-t .c-my,.tg-t .c-due,.tg-t .c-tags,.tg-t .c-note{grid-column:2 / span 2}
.tg-t td:empty{display:none}
.tg-n{margin-left:0}
}
";
}
