namespace AppNow.Platform.Packages.Makej.ai;

using System;

public static class CaseLabels
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static string SimpleState(string code) => (code ?? "") switch
    {
        "RESOLVED" => "Finished",
        "CANCELED" => "Cancelled",
        "OPEN" => "In progress",
        "NEW" => "New",
        _ => null,
    };

    public static string State(AppDatabase db, IBusinessContext ctx, Case c)
    {
        if (c?.Status == null) return "";
        return TenantModules.SimpleOnCurrent(db, ctx) ? SimpleState(c.Status.Code) ?? c.Status.Name : c.Status.Name;
    }

    public static string Product(AppDatabase db, IBusinessContext ctx) => "Product";
}
