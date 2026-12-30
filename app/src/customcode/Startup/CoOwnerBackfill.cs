namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Hosting;

public class CoOwnerBackfill(IAppDatabaseProvider database, IJetveoLogger logger) : IHostedService
{
    public System.Threading.Tasks.Task StartAsync(System.Threading.CancellationToken cancellationToken)
    {
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                using var db = database.CreateDbContext();

                var tenants = db.TenantSet.Select(t => t.Id).ToList();
                var ids = new List<Guid>();
                foreach (var tid in tenants)
                    ids.AddRange(db.WorkItemOwnerSet.Where(o => o.WorkItem.Tenant.Id == tid).Select(o => o.WorkItem.Id).Distinct().ToList());
                var filled = 0;
                foreach (var id in ids.Distinct())
                {
                    var w = db.WorkItemSet.FirstOrDefault(x => x.Id == id);
                    if (w == null) continue;
                    var tenantId = w.Tenant?.Id;
                    var people = db.WorkItemOwnerSet.Where(o => o.WorkItem.Id == id && o.Employee != null && o.WorkItem.Tenant.Id == tenantId).OrderBy(o => o.Order).Select(o => o.Employee).ToList();
                    if (people.Count == 0) continue;
                    w.CoOwnerPeople ??= new List<Employee>();
                    foreach (var e in people.GroupBy(e => e.Id).Select(g => g.First()).Where(e => !w.CoOwnerPeople.Any(x => x.Id == e.Id))) w.CoOwnerPeople.Add(e);
                    w.CoOwnersNotified = WorkItems.CoOwnerIds(w);
                    filled++;

                    var rows = db.WorkItemOwnerSet.Where(o => o.WorkItem.Id == id && o.WorkItem.Tenant.Id == tenantId).ToList();
                    db.WorkItemOwnerSet.DeleteRange(rows);
                }
                if (filled > 0) { db.SaveChanges(); logger.Info($"[CoOwners] the field Co-owners filled on {filled} tasks"); }
            }
            catch (Exception ex) { logger.Warning("[CoOwners] backfill failed: " + ex.Message); }
        });
        return System.Threading.Tasks.Task.CompletedTask;
    }

    public System.Threading.Tasks.Task StopAsync(System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
}
