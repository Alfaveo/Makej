namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public partial class WorkItemEvent : ITenantOwned { }

public static class WorkItemHistory
{

    public static WorkItemEvent Record(AppDatabase db, IBusinessContext ctx, WorkItem w, WorkItemState from, WorkItemState to, string note, string source, string byName = null, Employee byEmployee = null)
    {
        if (w == null) return null;
        var n = (note ?? "").Trim();
        if (from == to && n == "") return null;
        var by = !string.IsNullOrWhiteSpace(byName) ? byName.Trim() : ctx?.User?.Name ?? WorkItemInbox.SystemCloser;
        Employee who = byEmployee;
        if (who == null && string.IsNullOrWhiteSpace(byName)) { try { who = TenantContext.EmployeeOf(db, ctx); } catch { } }
        return db.WorkItemEventSet.Add(new WorkItemEvent
        {
            WorkItem = w, Tenant = w.Tenant, At = DateTime.Now, From = from?.Code ?? "", To = to?.Code ?? "", Note = n,
            By = by, Employee = who, Source = string.IsNullOrWhiteSpace(source) ? "HUMAN" : source.Trim().ToUpperInvariant(),
        });
    }

    public static string StateLabel(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "";
        var e = WorkItemState.AllEntries.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        return e?.Name ?? code;
    }

    public static IQueryable<WorkItemEvent> Of(AppDatabase db, WorkItem w)
    {
        var id = w?.Id ?? Guid.Empty;
        return db.WorkItemEventSet.Where(x => x.WorkItem.Id == id);
    }

    public static List<WorkItemEvent> ByPerson(AppDatabase db, Employee e, Tenant tenant, DateTime from, DateTime to)
    {
        if (e == null) return new List<WorkItemEvent>();
        var eid = e.Id;
        return db.WorkItemEventSet.Where(x => x.Employee.Id == eid && x.At >= from && x.At < to).OrderBy(x => x.At).ToList()
            .Where(x => tenant == null || x.Tenant.Id == tenant.Id).ToList();
    }

    public static List<PmStateEventDto> Export(AppDatabase db, WorkItem w)
    {
        var rows = Of(db, w).OrderBy(x => x.At).ToList();
        if (rows.Count == 0) return null;
        return rows.Select(x => new PmStateEventDto
        {
            At = x.At, By = string.IsNullOrWhiteSpace(x.By) ? null : x.By, From = string.IsNullOrWhiteSpace(x.From) ? null : x.From, To = x.To,
            Note = string.IsNullOrWhiteSpace(x.Note) ? null : x.Note, Source = string.IsNullOrWhiteSpace(x.Source) ? null : x.Source,
        }).ToList();
    }

    public static void Imported(AppDatabase db, WorkItem w, WorkItemState from, WorkItemState to, string note) =>
        db.WorkItemEventSet.Add(new WorkItemEvent { WorkItem = w, Tenant = w.Tenant, At = DateTime.Now, From = from?.Code ?? "", To = to?.Code ?? "", Note = (note ?? "").Trim(), By = "import", Source = "IMPORT" });

    static bool Near(DateTime a, DateTime b) => Math.Abs((a - b).TotalSeconds) < 1;

    public static void Import(AppDatabase db, WorkItem w, List<PmStateEventDto> list, ImportReport r, bool dry)
    {
        if (list == null) return;
        var existing = dry || w == null ? new List<WorkItemEvent>() : Of(db, w).ToList();
        foreach (var x in list)
        {
            r.Of("task history").InFile++;
            if (dry || w == null) continue;
            var at = x.At ?? DateTime.Now;
            var row = existing.FirstOrDefault(y => (y.From ?? "") == (x.From ?? "") && (y.To ?? "") == (x.To ?? "") && Near(y.At, at));
            r.Count("task history", row == null);
            if (row != null) continue;
            row = db.WorkItemEventSet.Add(new WorkItemEvent
            {
                WorkItem = w, Tenant = w.Tenant, At = at, From = x.From ?? "", To = x.To ?? "", Note = YamlIo.Text(x.Note) ?? "",
                By = x.By ?? "", Employee = YamlIo.Has(x.By) ? PlanImport.PersonOf(db, w.Tenant, x.By) : null, Source = YamlIo.Has(x.Source) ? x.Source : "IMPORT",
            });
            existing.Add(row);
        }
    }
}
