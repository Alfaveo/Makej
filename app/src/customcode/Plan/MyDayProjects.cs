namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public static partial class MyDayHtml
{

    public sealed class ProjectsView
    {
        public const string Owner = "owner", Deputy = "deputy", Team = "team";
        public const string ByDue = "due", ByRecent = "recent", ByOldest = "oldest";
        public static readonly string[] Roles = { Owner, Team };
        public static readonly string[] Orders = { ByDue, ByRecent, ByOldest };

        public HashSet<string> Role = new HashSet<string>();
        public List<Guid> Companies = new List<Guid>();
        public string Order = ByDue;

        public static ProjectsView Parse(string text)
        {
            var v = new ProjectsView();
            foreach (var part in (text ?? "").Split(';'))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var key = part.Substring(0, eq).Trim();
                var values = part.Substring(eq + 1).Split(',').Select(x => x.Trim()).Where(x => x != "").ToList();

                if (key == "r") foreach (var r in values) { var role = r == Deputy ? Team : r; if (Roles.Contains(role)) v.Role.Add(role); }
                else if (key == "c") foreach (var c in values) { if (Guid.TryParse(c, out var id) && !v.Companies.Contains(id)) v.Companies.Add(id); }
                else if (key == "o" && values.Count > 0 && Orders.Contains(values[0])) v.Order = values[0];
            }
            if (v.Role.Count == 0) v.Role.Add(Owner);
            return v;
        }

        public override string ToString() =>
            "r=" + string.Join(",", Roles.Where(Role.Contains))
            + (Companies.Count == 0 ? "" : ";c=" + string.Join(",", Companies.Select(c => c.ToString("D"))))
            + (Order == ByDue ? "" : ";o=" + Order);

        public ProjectsView With(Action<ProjectsView> change)
        {
            var v = Parse(ToString());
            change(v);
            if (v.Role.Count == 0) v.Role.Add(Owner);
            return v;
        }
    }

    static ProjectsView ProjectsViewOf(AppDatabase db, IBusinessContext ctx, string asked)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        if (string.IsNullOrWhiteSpace(asked)) return ProjectsView.Parse(me?.MyDayProjectsView);
        var v = ProjectsView.Parse(asked);
        var text = v.ToString();
        if (me != null && me.MyDayProjectsView != text)
        {
            try { App.Commands.SetMyDayProjectsView.InvokeAsync(new SetMyDayProjectsViewModel { View = text, Employee = me }, App.Security.TechnicalUsers.Scheduler); }
            catch (Exception ex) { App.Log.Warning($"[My day] the view of My projects was not remembered: {ex.Message}"); }
        }
        return v;
    }

    public static void RememberProjectsView(AppDatabase db, Employee person, string text)
    {
        if (person == null) return;
        var id = person.Id;
        var me = db.EmployeeSet.FirstOrDefault(e => e.Id == id);
        if (me == null) return;
        var v = ProjectsView.Parse(text).ToString();
        if (me.MyDayProjectsView == v) return;
        me.MyDayProjectsView = v;
        db.SaveChanges();
    }

    static void ApplyProjectsView(AppDatabase db, IBusinessContext ctx, Data d, ProjectsView v)
    {
        d.View = v;
        var inRole = d.AllMyProjects.Where(c => (v.Role.Contains(ProjectsView.Owner) && d.OwnerOf.Contains(c.Id))
            || (v.Role.Contains(ProjectsView.Team) && (d.DeputyOf.Contains(c.Id) || d.TeamOf.Contains(c.Id)))).ToList();
        d.ViewCompanies = inRole.Where(c => c.Company != null).GroupBy(c => c.Company.Id).Select(g => g.First().Company)
            .OrderBy(c => c.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ToList();
        var available = new HashSet<Guid>(d.ViewCompanies.Select(c => c.Id));

        d.ViewSelected = v.Companies.Where(available.Contains).ToList();
        var list = d.ViewSelected.Count == 0 ? inRole : inRole.Where(c => c.Company != null && d.ViewSelected.Contains(c.Company.Id)).ToList();

        var ordered = list.OrderByDescending(c => d.ProjectMessage.ContainsKey(c.Id));
        if (v.Order == ProjectsView.ByRecent)
        {
            if (d.LastWork == null) d.LastWork = LastWorkOn(db, ctx, d);
            DateTime? Last(Case c) => d.LastWork.TryGetValue(c.Id, out var at) ? at : (DateTime?)null;

            ordered = ordered.ThenByDescending(c => Last(c).HasValue).ThenByDescending(c => Last(c) ?? DateTime.MinValue)
                .ThenBy(c => c.PromisedDate ?? c.EstimatedFinish ?? DateTime.MaxValue);
        }
        else if (v.Order == ProjectsView.ByOldest) ordered = ordered.ThenBy(c => c.CreatedDate);
        else ordered = ordered.ThenBy(c => c.PromisedDate ?? c.EstimatedFinish ?? DateTime.MaxValue);
        d.MyProjects = ordered.ThenBy(c => c.Name).ToList();
    }

    static Dictionary<Guid, DateTime> LastWorkOn(AppDatabase db, IBusinessContext ctx, Data d)
    {
        var last = new Dictionary<Guid, DateTime>();
        var ids = d.AllMyProjects.Select(c => c.Id).ToList();
        if (ids.Count == 0 || ctx?.User == null) return last;
        void Add(Guid id, DateTime at) { if (!last.TryGetValue(id, out var x) || at > x) last[id] = at; }
        var user = ctx.User;
        foreach (var a in db.ActivitySet.Where(a => a.Case != null && ids.Contains(a.Case.Id) && a.Employee.Account == user)
                     .Select(a => new { CaseId = a.Case.Id, a.DateStart }).ToList())
            Add(a.CaseId, a.DateStart);
        var mid = TenantContext.EmployeeOf(db, ctx)?.Id;
        if (mid != null)
            foreach (var x in db.WorkItemEventSet.Where(x => x.Employee != null && x.Employee.Id == mid && x.WorkItem.Case != null && ids.Contains(x.WorkItem.Case.Id))
                         .Select(x => new { CaseId = x.WorkItem.Case.Id, x.At }).ToList())
                Add(x.CaseId, x.At);
        foreach (var w in db.WorkItemSet.Where(w => w.Case != null && ids.Contains(w.Case.Id) && w.CreatedBy == user)
                     .Select(w => new { CaseId = w.Case.Id, w.CreatedDate }).ToList())
            Add(w.CaseId, w.CreatedDate);
        return last;
    }

    static string ProjectsViewUrl(ProjectsView v)
    {
        var url = Rel(App.Urls.Pages.Inbox.Generate(new InboxModel { ProjectsView = v.ToString() }));
        var q = url.IndexOf('?');
        if (q < 0) return url;
        var keep = url.Substring(q + 1).Split('&').Where(x => x.StartsWith("ProjectsView=", StringComparison.Ordinal)).ToList();
        return url.Substring(0, q) + (keep.Count == 0 ? "" : "?" + string.Join("&", keep));
    }

    static string ViewChip(ProjectsView target, string text, bool on, string title = null, string cls = "tg-f") =>
        "<a class=\"" + cls + (on ? " on" : "") + "\" href=\"" + E(ProjectsViewUrl(target)) + "\""
        + (string.IsNullOrEmpty(title) ? "" : " title=\"" + E(title) + "\"") + ">" + E(text) + "</a>";

    static string ProjectsBar(Data d)
    {
        var v = d.View ?? ProjectsView.Parse(null);
        var sb = new StringBuilder("<div class=\"tg md-pf\"><div class=\"tg-bar\">");
        sb.Append("<span class=\"md-pf-l\">").Append(E("Role")).Append("</span>");
        foreach (var (role, en, cs, tip) in new[]
                 {
                     (ProjectsView.Owner, "Owner", "Owner", "The projects I own"),
                     (ProjectsView.Team, "Team", "Team", "The projects where I am the deputy or in the team"),
                 })
        {
            var on = v.Role.Contains(role);
            sb.Append(ViewChip(v.With(x => { if (on) x.Role.Remove(role); else x.Role.Add(role); }), L(en, cs), on, tip));
        }

        sb.Append("<span class=\"md-pf-sep\"></span><span class=\"md-pf-l\">").Append(E("Order")).Append("</span><span class=\"tg-seg\">");
        foreach (var (order, en, cs, tip) in new[]
                 {
                     (ProjectsView.ByDue, "Due date", "Due date", "The nearest due date first"),
                     (ProjectsView.ByRecent, "Recent", "Recent", "Where I worked last first"),
                     (ProjectsView.ByOldest, "Oldest", "Oldest", "The oldest project first"),
                 })
            sb.Append(ViewChip(v.With(x => x.Order = order), L(en, cs), v.Order == order, tip));
        sb.Append("</span></div>");

        if (d.ViewCompanies.Count > 1 || d.ViewSelected.Count > 0)
        {
            sb.Append("<div class=\"tg-bar\"><span class=\"md-pf-l\">").Append(E("Customers")).Append("</span>");
            foreach (var c in d.ViewCompanies)
            {
                var on = d.ViewSelected.Contains(c.Id);
                var chosen = on ? d.ViewSelected.Where(id => id != c.Id).ToList() : d.ViewSelected.Concat(new[] { c.Id }).ToList();
                sb.Append(ViewChip(v.With(x => x.Companies = chosen), c.Name, on));
            }
            if (d.ViewSelected.Count > 0)
                sb.Append(ViewChip(v.With(x => x.Companies = new List<Guid>()), "All", false, null, "tg-clear"));
            sb.Append("</div>");
        }
        sb.Append("</div>");
        return sb.ToString();
    }

    const string ProjectsCss = @"
.md-pf .tg-bar{margin:0 0 8px}
.md-pf .tg-bar:last-child{margin-bottom:var(--md-gap)}
.md .md-pf-l{font-size:var(--md-small);color:var(--md-muted)}
.md .md-pf-sep{width:1px;height:18px;margin:0 4px;background:var(--md-muted);opacity:.3}
.md-list>.md-empty{margin:0;padding:var(--md-pv) var(--md-ph)}
";
}
