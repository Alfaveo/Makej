namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MeetingRules
{
    [ThreadStatic] static int importing;

    public static void Importing(Action body)
    {
        importing++;
        try { body(); }
        finally { importing--; }
    }

    public static bool MayCreate(AppDatabase db, IBusinessContext ctx, Meeting m)
    {
        if (m == null) return false;
        if (importing > 0) return true;
        return ProjectsOk(db, ctx, m, new List<Guid>());
    }

    public static bool MayUpdate(AppDatabase db, IBusinessContext ctx, Meeting m)
    {
        if (m == null) return false;
        if (importing > 0) return true;
        var id = m.Id;
        var stored = db.MeetingSet.Where(x => x.Id == id).SelectMany(x => x.Projects).Select(c => c.Id).ToList();
        return ProjectsOk(db, ctx, m, stored);
    }

    static bool ProjectsOk(AppDatabase db, IBusinessContext ctx, Meeting m, List<Guid> stored)
    {
        var tenant = m.Tenant;
        foreach (var c in MeetingCases.Of(m))
        {
            if (tenant != null && c.Tenant != null && c.Tenant.Id != tenant.Id) return false;
            if (!stored.Contains(c.Id) && !Scope.CanView(db, ctx, c)) return false;
        }
        return true;
    }
}
