namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Hosting;

public class MeetingProjectsBackfill(IAppDatabaseProvider database, IJetveoLogger logger) : IHostedService
{
    public System.Threading.Tasks.Task StartAsync(System.Threading.CancellationToken cancellationToken)
    {
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try { var n = Run(database); if (n > 0) logger.Info($"[MeetingProjects] the main project moved into the projects of {n} meetings"); }
            catch (Exception ex) { logger.Warning("[MeetingProjects] backfill failed: " + ex.Message); }
        });
        return System.Threading.Tasks.Task.CompletedTask;
    }

    public static int Run(IAppDatabaseProvider database)
    {
        using var db = database.CreateDbContext();
        return Run(db);
    }

    public static int Run(AppDatabase db)
    {
        var ids = db.MeetingSet.Where(m => m.Case != null).Select(m => m.Id).ToList();
        var moved = 0;
        foreach (var id in ids)
        {
            var m = db.MeetingSet.FirstOrDefault(x => x.Id == id);
            if (m?.Case == null) continue;
            MeetingCases.Add(m, m.Case);
            m.Tenant ??= m.Case.Tenant;
            m.Case = null;
            moved++;
        }
        if (moved > 0) db.SaveChanges();
        return moved;
    }

    public System.Threading.Tasks.Task StopAsync(System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
}
