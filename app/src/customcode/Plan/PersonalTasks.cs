namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class PersonalTasks
{
    static string L(string en, string cs) => Lang.L(en, cs);

    public static Employee Me(AppDatabase db, IBusinessContext ctx) => TenantContext.EmployeeOf(db, ctx);

    static Tenant CurrentTenant(AppDatabase db, IBusinessContext ctx) => TenantContext.Current(db, ctx);

    public static bool CanMark(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && WorkItems.IsWork(w) && Me(db, ctx) != null && Scope.CanView(db, ctx, w) && !Access.IsExternal(db, ctx) && Access.CanWrite(db, ctx);

    public static bool CanSetProgress(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && WorkItems.IsWork(w) && WorkItems.CanUpdate(db, ctx, w);

    public static bool IsMineRow(AppDatabase db, IBusinessContext ctx, WorkItemPersonal p)
    {
        var me = Me(db, ctx);
        return p != null && me != null && p.Employee != null && p.Employee.Id == me.Id && p.WorkItem != null
            && Scope.CanView(db, ctx, p.WorkItem) && !Access.IsExternal(db, ctx) && Access.CanWrite(db, ctx);
    }

    public static bool CanSetState(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && WorkItems.IsWork(w) && (WorkItems.CanUpdate(db, ctx, w) || (Access.Can(ctx, db, Permission.PlanWrite) && Scope.CanView(db, ctx, w)));

    public static bool CanSetDue(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && WorkItems.IsWork(w) && !TenantModules.On(db, w, TenantModule.Plan) && WorkItems.CanUpdate(db, ctx, w);

    public static IEnumerable<WorkItemState> CellStates(WorkItemState current) =>
        WorkItems.StatesInOrder().Where(s => s != WorkItemState.DISMISSED || s == current).ToList();

    public static bool IsMine(AppDatabase db, IBusinessContext ctx, PersonalTag t)
    {
        var me = Me(db, ctx);
        return t != null && me != null && t.Owner != null && t.Owner.Id == me.Id;
    }

    public static WorkItemPersonal Of(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        var me = Me(db, ctx);
        if (me == null || w == null) return null;
        var eid = me.Id; var wid = w.Id;
        return db.WorkItemPersonalSet.FirstOrDefault(p => p.Employee.Id == eid && p.WorkItem.Id == wid);
    }

    public static Dictionary<Guid, WorkItemPersonal> Mine(AppDatabase db, IBusinessContext ctx, ICollection<Guid> taskIds)
    {
        var me = Me(db, ctx);
        if (me == null || taskIds == null || taskIds.Count == 0) return new Dictionary<Guid, WorkItemPersonal>();
        var eid = me.Id; var ids = taskIds.ToList();
        return db.WorkItemPersonalSet.Where(p => p.Employee.Id == eid && p.WorkItem != null && ids.Contains(p.WorkItem.Id)).ToList()
            .GroupBy(p => p.WorkItem.Id).ToDictionary(g => g.Key, g => g.First());
    }

    public static bool Marked(WorkItemPersonal p) =>
        p != null && (p.Star || p.Watch || p.MyDueDate != null || (p.Tags != null && p.Tags.Any()) || !string.IsNullOrWhiteSpace(p.MyNote));

    public static List<Guid> MarkedTaskIds(AppDatabase db, IBusinessContext ctx)
    {
        var me = Me(db, ctx);
        if (me == null) return new List<Guid>();
        var eid = me.Id;
        return db.WorkItemPersonalSet.Where(p => p.Employee.Id == eid && p.WorkItem != null && (p.Star || p.Watch || p.MyDueDate != null || p.Tags.Any() || p.MyNote != ""))
            .Select(p => p.WorkItem.Id).ToList();
    }

    public static Dictionary<Guid, string> Notes(AppDatabase db, IBusinessContext ctx, ICollection<Guid> taskIds) =>
        Mine(db, ctx, taskIds).ToDictionary(x => x.Key, x => x.Value.MyNote ?? "");

    public static IQueryable<WorkItemPersonal> MyRows(AppDatabase db, IBusinessContext ctx)
    {
        var me = Me(db, ctx);
        if (me == null || Access.IsExternal(db, ctx)) return db.WorkItemPersonalSet.Where(p => false);
        var eid = me.Id;
        var ids = WorkItems.Visible(db, ctx, db.WorkItemSet).Select(w => w.Id).ToList();
        return db.WorkItemPersonalSet.Where(p => p.Employee.Id == eid && p.WorkItem != null && ids.Contains(p.WorkItem.Id));
    }

    public static bool Solves(WorkItemPersonal p) =>
        p?.WorkItem != null && p.Employee != null
        && ((p.WorkItem.Assignee != null && p.WorkItem.Assignee.Id == p.Employee.Id) || (p.WorkItem.CoOwnerPeople ?? new List<Employee>()).Any(e => e != null && e.Id == p.Employee.Id));

    public static string SortKey(WorkItemPersonal p)
    {
        var w = p?.WorkItem;
        if (w == null) return "9";
        return (WorkItems.IsOpen(w) ? "0" : "1") + (p.Star ? "0" : "1")
            + (w.DueDate.HasValue ? w.DueDate.Value.ToString("yyyyMMdd") : "99999999") + ActionList.CodeSort(w);
    }

    public static string TagChips(WorkItemPersonal p) =>
        p == null ? "" : string.Join("&#8202; ", p.Tags.OrderBy(t => t.Name ?? "", StringComparer.CurrentCultureIgnoreCase).Select(t =>
            "<span class=\"jv-shell-search__shortcut\" style=\"font-size:0.8125rem;" + ChipColours(t.Color?.Code) + "\">&nbsp;"
            + System.Net.WebUtility.HtmlEncode(t.Name ?? "").Replace(" ", "&nbsp;") + "&nbsp;</span>"));

    public static string TagNames(WorkItemPersonal p) =>
        p == null ? "" : string.Join(", ", p.Tags.Select(t => t.Name ?? "").OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase));

    static string ChipColours(string code) => (code ?? "GREY") switch
    {
        "RED" => "background-color:#fde2e1;color:#a3191e", "ORANGE" => "background-color:#fde8d4;color:#9a3d06",
        "YELLOW" => "background-color:#fbf1c7;color:#7a5a00", "GREEN" => "background-color:#dcf3e2;color:#1f6e35",
        "BLUE" => "background-color:#dfeafd;color:#1d4ed8", "PURPLE" => "background-color:#ece3fc;color:#6d28d9",
        "PINK" => "background-color:#fce1ef;color:#a3185d", _ => "background-color:#eef0f3;color:#3b4250",
    };

    public static bool Late(WorkItemPersonal p) =>
        p?.WorkItem != null && WorkItems.IsOpen(p.WorkItem) && p.WorkItem.DueDate.HasValue && p.WorkItem.DueDate.Value.Date < DateTime.Today;

    public static bool MyLate(WorkItemPersonal p) =>
        p?.WorkItem != null && WorkItems.IsOpen(p.WorkItem) && p.MyDueDate.HasValue && p.MyDueDate.Value.Date < DateTime.Today;

    public static List<PersonalTag> MyTags(AppDatabase db, IBusinessContext ctx)
    {
        var me = Me(db, ctx);
        if (me == null) return new List<PersonalTag>();
        var eid = me.Id;
        var tenant = CurrentTenant(db, ctx);
        var q = db.PersonalTagSet.Where(t => t.Owner.Id == eid);
        if (tenant != null) { var tid = tenant.Id; q = q.Where(t => t.Tenant.Id == tid); }
        return q.ToList().OrderBy(t => t.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static IQueryable<PersonalTag> MyTagsQuery(AppDatabase db, IBusinessContext ctx)
    {
        var ids = MyTags(db, ctx).Select(t => t.Id).ToList();
        return db.PersonalTagSet.Where(t => ids.Contains(t.Id));
    }

    public static int TagUses(AppDatabase db, IBusinessContext ctx, PersonalTag t)
    {
        var me = Me(db, ctx);
        if (me == null || t == null) return 0;
        var eid = me.Id; var tid = t.Id;
        return db.WorkItemPersonalSet.Count(p => p.Employee.Id == eid && p.Tags.Any(x => x.Id == tid));
    }

    static WorkItemPersonal Ensure(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (!CanMark(db, ctx, w)) throw new BusinessException("You cannot mark this task.");
        return EnsureRow(db, ctx, w);
    }

    public static WorkItemPersonal EnsureRow(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        Of(db, ctx, w) ?? NewRow(db, w, Me(db, ctx));

    static WorkItemPersonal NewRow(AppDatabase db, WorkItem w, Employee e) =>
        db.WorkItemPersonalSet.Add(new WorkItemPersonal
        {
            WorkItem = w, Employee = e, Tenant = w.Tenant, MyNote = "",
            State = w.State ?? WorkItemState.OPEN, Progress = w.Progress, DueDate = w.DueDate?.Date, Assignee = w.Assignee,
            Priority = w.Priority ?? Priority.NONE,
        });

    public static void Watch(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        var p = Ensure(db, ctx, w);
        p.Watch = true;
    }

    public static void TaskChanged(AppDatabase db, WorkItem w)
    {
        if (w == null || !WorkItems.IsWork(w)) return;
        EnsureTeam(db, w);
        EnsureMembers(db, w);
        CopyToRows(db, w);
    }

    static List<Employee> Members(AppDatabase db, Tenant tenant) =>
        Scope.PeopleOf(db, tenant, db.EmployeeSet.Where(e => e.Account != null).ToList());

    public static void EnsureMembers(AppDatabase db, WorkItem w)
    {
        if (w == null || !WorkItems.IsWork(w)) return;
        var rows = RowsOf(db, w);
        foreach (var e in Members(db, w.Tenant))
            if (!rows.Any(r => r.Employee != null && r.Employee.Id == e.Id)) rows.Add(NewRow(db, w, e));
    }

    public static int EnsureMine(AppDatabase db, IBusinessContext ctx)
    {
        var me = Me(db, ctx);
        if (me == null || Access.IsExternal(db, ctx)) return 0;
        return EnsureFor(db, me, TenantContext.Current(db, ctx));
    }

    public static int EnsureFor(AppDatabase db, Employee e, Tenant tenant)
    {
        if (e == null) return 0;
        var eid = e.Id;
        var work = WorkItemKind.WORK;

        var q = Scope.TenantWorkItems(db, tenant, db.WorkItemSet).Where(w => w.Kind == work);
        var have = db.WorkItemPersonalSet.Where(p => p.Employee.Id == eid && p.WorkItem != null).Select(p => p.WorkItem.Id).ToHashSet();
        var n = 0;
        foreach (var w in q.ToList().Where(w => !have.Contains(w.Id))) { NewRow(db, w, e); n++; }
        return n;
    }

    static List<WorkItemPersonal> RowsOf(AppDatabase db, WorkItem w)
    {
        var wid = w.Id;
        var rows = db.WorkItemPersonalSet.Where(p => p.WorkItem.Id == wid).ToList();
        foreach (var p in db.WorkItemPersonalSet.Local.Where(p => p.WorkItem != null && p.WorkItem.Id == wid))
            if (!rows.Contains(p)) rows.Add(p);
        return rows;
    }

    public static void EnsureTeam(AppDatabase db, WorkItem w)
    {
        if (w == null || !WorkItems.IsWork(w)) return;
        var team = new List<Employee>();
        if (w.Assignee != null) team.Add(w.Assignee);
        foreach (var e in w.CoOwnerPeople ?? new List<Employee>())
            if (e != null && !team.Any(x => x.Id == e.Id)) team.Add(e);
        var rows = RowsOf(db, w);
        foreach (var e in team)
            if (!rows.Any(r => r.Employee != null && r.Employee.Id == e.Id)) rows.Add(NewRow(db, w, e));

    }

    public static int EnsureTeamAll(AppDatabase db)
    {
        var work = WorkItemKind.WORK;
        var n = 0;

        foreach (var company in db.TenantSet.ToList())
            foreach (var w in Scope.TenantWorkItems(db, company, db.WorkItemSet).Where(x => x.Kind == work).ToList())
            {
                TaskChanged(db, w);
                if (++n % 200 == 0) db.SaveChanges();
            }
        return n;
    }

    public static void CopyToRows(AppDatabase db, WorkItem w)
    {
        if (w == null) return;
        var due = w.DueDate?.Date;
        foreach (var r in RowsOf(db, w))
        {
            if (w.State != null && r.State != w.State) r.State = w.State;
            if (r.Progress != w.Progress) r.Progress = w.Progress;
            if (r.DueDate != due) r.DueDate = due;
            if (r.Assignee?.Id != w.Assignee?.Id) r.Assignee = w.Assignee;
            if (w.Priority != null && r.Priority != w.Priority) r.Priority = w.Priority;
        }
    }

    public static void PushToTask(AppDatabase db, IBusinessContext ctx, WorkItemPersonal p)
    {
        var w = p?.WorkItem;
        if (w == null) return;
        var due = w.DueDate?.Date;
        var stateDiff = p.State != null && p.State != w.State;
        var progressDiff = p.Progress != w.Progress;
        var dueDiff = p.DueDate?.Date != due;
        var assigneeDiff = p.Assignee?.Id != w.Assignee?.Id;
        var priorityDiff = p.Priority != null && p.Priority != w.Priority;
        if (!stateDiff && !progressDiff && !dueDiff && !assigneeDiff && !priorityDiff) return;
        if (!IsMineRow(db, ctx, p)) throw new BusinessException("This is not your row.");
        if (stateDiff)
        {
            if (!CanSetState(db, ctx, w)) throw new BusinessException("You cannot change the state of this task.");
            if (p.State == WorkItemState.DISMISSED)
                throw new BusinessException("A task is cancelled with its reason: open it and use Change state.");
            WorkItems.SetState(db, ctx, w, p.State, null);
        }
        if (progressDiff && p.Progress != w.Progress) SetProgress(db, ctx, w, p.Progress);
        if (dueDiff)
        {
            if (!CanSetDue(db, ctx, w))
                throw new BusinessException(TenantModules.On(db, w, TenantModule.Plan)
                    ? "With the plan the due date is shifted on the task's page (Shift due date, with its reason)."
                    : "You cannot change the due date of this task.");
            w.DueDate = p.DueDate?.Date;
        }
        if (assigneeDiff)
        {
            if (!WorkItems.CanUpdate(db, ctx, w)) throw new BusinessException("You cannot change the assignee of this task.");
            if (p.Assignee != null && !Scope.ActiveEmployees(db, ctx, db.EmployeeSet).Any(e => e.Id == p.Assignee.Id))
                throw new BusinessException("This person cannot get the task.");
            w.Assignee = p.Assignee;
            EnsureTeam(db, w);
        }
        if (priorityDiff)
        {
            if (!WorkItems.CanUpdate(db, ctx, w)) throw new BusinessException("You cannot change the priority of this task.");
            w.Priority = p.Priority;
        }
        CopyToRows(db, w);
    }

    public static void ProgressEdited(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        if (w == null || !WorkItems.IsWork(w)) return;
        if (w.Progress < 0) w.Progress = 0;
        if (w.Progress > 100) w.Progress = 100;
        if (w.Progress >= 100 && WorkItems.IsOpen(w)) WorkItems.SetState(db, ctx, w, WorkItemState.DONE, null);
        else if (w.Progress > 0 && w.State == WorkItemState.OPEN) WorkItems.SetState(db, ctx, w, WorkItemState.IN_PROGRESS, null);
    }

    public static bool ToggleStar(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        var p = Ensure(db, ctx, w);
        p.Star = !p.Star;
        return p.Star;
    }

    public static void SetMyDue(AppDatabase db, IBusinessContext ctx, WorkItem w, DateTime? date)
    {
        var p = Ensure(db, ctx, w);
        p.MyDueDate = date?.Date;
    }

    public static List<PersonalTag> TagsToAdd(AppDatabase db, IBusinessContext ctx, WorkItem w)
    {
        var on = Of(db, ctx, w)?.Tags.Select(t => t.Id).ToHashSet() ?? new HashSet<Guid>();
        return MyTags(db, ctx).Where(t => !on.Contains(t.Id)).ToList();
    }

    public static void AddTag(AppDatabase db, IBusinessContext ctx, WorkItem w, PersonalTag tag, string newName, TagColor newColor)
    {
        var p = Ensure(db, ctx, w);
        var mine = MyTags(db, ctx);
        var picked = new List<PersonalTag>();
        if (tag != null)
        {
            if (!mine.Any(t => t.Id == tag.Id)) throw new BusinessException("This is not your tag.");
            picked.Add(tag);
        }
        if (!string.IsNullOrWhiteSpace(newName))
        {
            var name = newName.Trim();
            picked.Add(mine.FirstOrDefault(t => string.Equals((t.Name ?? "").Trim(), name, StringComparison.CurrentCultureIgnoreCase))
                ?? CreateTag(db, ctx, name, newColor));
        }
        if (picked.Count == 0) throw new BusinessException("Choose a tag or write a new one.");
        foreach (var t in picked.Where(t => !p.Tags.Any(x => x.Id == t.Id))) p.Tags.Add(t);
    }

    public static void SetTags(AppDatabase db, IBusinessContext ctx, WorkItemPersonal p, IEnumerable<PersonalTag> tags)
    {
        if (!IsMineRow(db, ctx, p)) throw new BusinessException("This is not your row.");
        var mine = MyTags(db, ctx).Select(t => t.Id).ToHashSet();
        var chosen = (tags ?? new List<PersonalTag>()).Where(t => t != null).ToList();
        if (chosen.Any(t => !mine.Contains(t.Id))) throw new BusinessException("This is not your tag.");
        foreach (var t in p.Tags.Where(t => !chosen.Any(c => c.Id == t.Id)).ToList()) p.Tags.Remove(t);
        foreach (var t in chosen.Where(t => !p.Tags.Any(x => x.Id == t.Id))) p.Tags.Add(t);
    }

    public static void RemoveTag(AppDatabase db, IBusinessContext ctx, WorkItem w, PersonalTag tag)
    {
        if (!IsMine(db, ctx, tag)) throw new BusinessException("This is not your tag.");
        var p = Of(db, ctx, w);
        var on = p?.Tags.FirstOrDefault(t => t.Id == tag.Id);
        if (on != null) p.Tags.Remove(on);
    }

    public static PersonalTag CreateTag(AppDatabase db, IBusinessContext ctx, string name, TagColor color)
    {
        var me = Me(db, ctx) ?? throw new BusinessException("You have no person record in this company.");
        if (Access.IsExternal(db, ctx)) throw new BusinessException("A partner has no tags.");
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new BusinessException("Write the tag's name.");
        if (name.Length > 40) name = name.Substring(0, 40);
        if (MyTags(db, ctx).Any(t => string.Equals((t.Name ?? "").Trim(), name, StringComparison.CurrentCultureIgnoreCase)))
            throw new BusinessException("You already have a tag of this name.");
        return db.PersonalTagSet.Add(new PersonalTag { Name = name, Color = color ?? TagColor.GREY, Owner = me, Tenant = CurrentTenant(db, ctx) });
    }

    public static string SetProgress(AppDatabase db, IBusinessContext ctx, WorkItem w, long value)
    {
        if (!CanSetProgress(db, ctx, w)) throw new BusinessException("You cannot change this task (only an open task, its assignee, team or who writes the plan).");
        if (value < 0 || value > 100) throw new BusinessException("Write a number from 0 to 100.");
        w.Progress = value;
        if (value >= 100)
        {
            WorkItems.SetState(db, ctx, w, WorkItemState.DONE, null);
            return "Done (100 %).";
        }
        if (value > 0 && w.State == WorkItemState.OPEN) WorkItems.SetState(db, ctx, w, WorkItemState.IN_PROGRESS, null);
        return $"{value} %";
    }

    public static void ProgressByState(WorkItem w, WorkItemState state)
    {
        if (w == null) return;
        if (state == WorkItemState.DONE) w.Progress = 100;
        else if (state == WorkItemState.OPEN) w.Progress = 0;
        else if (WorkItems.IsOpen(state) && w.Progress >= 100) w.Progress = 90;
    }

    public static CommandResult Back(string back, string message)
    {
        var b = (back ?? "").Trim();
        if (b.StartsWith("/") && !b.StartsWith("//") && !b.Contains("\\") && !b.Contains("://") && b.Length < 2000)
            return new RedirectResult(b, RedirectResult.Target.SameTab);
        return new CommandResult(true, message);
    }
}
