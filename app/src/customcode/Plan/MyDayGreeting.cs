namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class MyDayGreeting
{
    public static string Title(AppDatabase db, IBusinessContext ctx)
    {

        if (MyDayFocus.Assistant(db, ctx)) return "My day";

        var first = FirstName(TenantContext.EmployeeOf(db, ctx)?.Name ?? CustomerAccess.Of(db, ctx)?.Contact?.Name);
        var hour = DateTime.Now.Hour;
        var hello = ((hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening"));
        if (first.Length == 0) return hello;
        return hello + ", " + (first);
    }

    public static string FirstName(string name) =>
        (name ?? "").Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
}
