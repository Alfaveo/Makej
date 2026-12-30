namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;
using System.Text;

public static partial class MyDayHtml
{
    static string RenderCustomer(AppDatabase db, IBusinessContext ctx)
    {
        var approvals = CustomerAccess.Approvals(db, ctx, db.ProductApprovalSet).ToList();
        var forMe = CustomerAccess.ForMe(db, ctx, db.WorkItemSet).ToList();
        var news = CustomerAccess.FromTeam(db, ctx, db.CaseMessageSet, 14).Take(5).ToList();
        var projects = CustomerAccess.RunningProjects(db, ctx, db.CaseSet).ToList();
        var requests = CustomerAccess.OpenRequests(db, ctx, db.RequestSet).ToList();

        var sb = new StringBuilder("<div class=\"md\">");
        sb.Append("<div class=\"md-sum\">");
        Figure(sb, forMe.Count.ToString(), "My tasks", null, forMe.Count > 0 ? "" : "zero", App.Urls.Pages.Customer_tasks.Generate());
        Figure(sb, approvals.Count.ToString(), "Waiting for me", null, approvals.Count > 0 ? "warn" : "zero");
        Figure(sb, projects.Count.ToString(), "Open projects", null, projects.Count > 0 ? "" : "zero", App.Urls.Pages.Customer_projects.Generate());
        Figure(sb, requests.Count.ToString(), "My requests", null, requests.Count > 0 ? "info" : "zero", App.Urls.Pages.Customer_requests.Generate());
        sb.Append("</div>");

        var any = CustomerWaiting(sb, db, ctx, approvals, news);
        any |= CustomerProjects(sb, db, ctx, projects);
        any |= CustomerTasks(sb, db, ctx, forMe);
        any |= CustomerRequests(sb, requests);
        if (!any) sb.Append("<p class=\"md-empty\">").Append(E("Nothing waits for you. Have a good day.")).Append("</p>");
        sb.Append("</div>");
        return sb.ToString();
    }

    static string WriteAct(Case project, WorkItem task, string name) =>
        Act(App.Urls.Pages.CustomerWriteMessage.GenerateModal(new CustomerWriteMessageModel { Project = project ?? task?.Case, Task = task }), GEnvelope, name, "go");

    static string TaskChip(WorkItem w)
    {
        var state = SimpleStates.Of(w);
        var cls = state == SimpleStates.Running ? "prop" : state == SimpleStates.Waiting ? "info" : state == SimpleStates.Done ? "req"
            : state == SimpleStates.Cancelled ? "bad" : "pri";
        return Tag(SimpleStates.Label(state), cls);
    }

    static bool CustomerWaiting(StringBuilder sb, AppDatabase db, IBusinessContext ctx, System.Collections.Generic.List<ProductApproval> approvals,
        System.Collections.Generic.List<CaseMessage> news)
    {
        var count = approvals.Count + news.Count;
        if (count == 0) return false;
        Head(sb, "ask", "Waiting for you", count, null);

        foreach (var a in approvals)
        {
            var url = ProductApprovals.Url(db, a);
            var name = "Agree or reject";
            var act = "<a class=\"md-act ok\" href=\"" + E(url) + "\" title=\"" + E(name) + "\" aria-label=\"" + E(name) + "\">" + GCheck + "</a>";
            var project = CustomerAccess.SeenProject(db, ctx, a.Case);
            Row(sb, "", Icon(GStar, "Product approval", "prop"), Tag("Approve", "prop"), null,
                "<a class=\"md-go\" href=\"" + E(url) + "\">" + E("Product approval: " + (a.Case?.Name ?? "")) + "</a>",
                Meta(E(a.SentBy?.Name ?? ""), project == null ? "" : In(App.Urls.Pages.Case_detail.Generate(project), project.Name)),
                E(HelpdeskOverview.Age(a.SentAt)), act);
        }

        foreach (var m in news)
        {

            var project = Requests.ProjectOf(m);
            if (project == null) continue;
            var ofTask = Requests.TaskOf(m);
            var task = ofTask != null && CustomerAccess.CanView(db, ctx, ofTask) ? ofTask : null;
            var url = task != null ? App.Urls.Pages.Work_item_detail.Generate(task) : App.Urls.Pages.Case_detail.Generate(project);
            Row(sb, "", Icon(GEnvelope, "Message from the team", "info"), Tag("Message", "info"), null,
                Go(url, string.IsNullOrWhiteSpace(m.Subject) ? project.Name ?? "" : m.Subject),
                Meta(E(CustomerAccess.MessageFrom(m)), task != null ? In(App.Urls.Pages.Case_detail.Generate(project), project.Name) : ""),
                E(HelpdeskOverview.Age(m.CreatedAt)), WriteAct(project, task, "Reply"));
        }
        Foot(sb);
        return true;
    }

    static bool CustomerProjects(StringBuilder sb, AppDatabase db, IBusinessContext ctx, System.Collections.Generic.List<Case> projects)
    {
        if (projects.Count == 0) return false;
        Head(sb, "projects", "My projects", projects.Count, null);
        foreach (var p in projects)
        {
            var due = CustomerAccess.Deadline(p);
            var late = due.HasValue && due.Value.Date < DateTime.Today;
            var next = CustomerAccess.NextMilestoneText(db, ctx, p);
            var side = due.HasValue
                ? "<span" + (late ? " class=\"md-late\"" : "") + " title=\"" + E("Due date") + "\">" + E("due " + Lang.Day(due.Value)) + "</span>" : "";
            Row(sb, late ? "late" : "", Icon("", "", ""), Chip(SimpleStates.Of(p)), null, Go(App.Urls.Pages.Case_detail.Generate(p), p.Name),
                next == "" ? "" : E("Next milestone: " + next), side, WriteAct(p, null, "Write a message"));
        }
        Foot(sb);
        return true;
    }

    static bool CustomerTasks(StringBuilder sb, AppDatabase db, IBusinessContext ctx, System.Collections.Generic.List<WorkItem> tasks)
    {
        if (tasks.Count == 0) return false;
        Head(sb, "tasks", "My tasks", tasks.Count, null);
        foreach (var w in tasks)
        {
            var late = MyDayAlfa.Late(w);
            var due = MyDayAlfa.Due(w);
            var when = due == "" ? "" : E(due) + (late ? "<small>" + E("overdue") + "</small>" : "");
            var project = CustomerAccess.SeenProject(db, ctx, w.Case);
            Row(sb, late ? "late" : "", Icon("", "", ""), TaskChip(w), when, Go(App.Urls.Pages.Work_item_detail.Generate(w), CustomerAccess.TaskName(w)),
                project == null ? "" : In(App.Urls.Pages.Case_detail.Generate(project), project.Name), "",
                WriteAct(w.Case, w, "Write a message"));
        }
        Foot(sb);
        return true;
    }

    static bool CustomerRequests(StringBuilder sb, System.Collections.Generic.List<Request> requests)
    {
        if (requests.Count == 0) return false;
        Head(sb, "", "My requests", requests.Count, null);
        foreach (var r in requests)
        {
            var priority = r.CustomerPriority == null ? "" : "priority " + r.CustomerPriority.Name;
            var order = r.CustomerRank.HasValue ? "your order " + r.CustomerRank.Value : "";
            Row(sb, "", Icon(GRequest, "Request", "req"), Tag(CustomerAccess.RequestStateText(r), "req"), null,
                Go(App.Urls.Pages.Customer_request_view.Generate(r), Requests.Label(r)), E(Meta(priority, order)), E(HelpdeskOverview.Age(r.ReceivedAt)),
                Act(App.Urls.Pages.CustomerSetRequestPriority.GenerateModal(new CustomerSetRequestPriorityModel { Request = r, Priority = r.CustomerPriority }),
                    GStar, "Priority", "muted"));
        }
        Foot(sb);
        return true;
    }
}
