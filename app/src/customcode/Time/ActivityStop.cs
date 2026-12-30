namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class ActivityStop
{
    public static bool KeepsEnd(AppDatabase db, Activity a)
    {
        if (a == null || a.DateStop <= a.DateStart) return false;
        var id = a.Id;
        if (!db.ActivitySet.Any(x => x.Id == id)) return true;
        var byDefault = a.DateStart.AddMinutes(15);
        return Math.Abs((a.DateStop - byDefault).TotalMinutes) > 1;
    }
}
