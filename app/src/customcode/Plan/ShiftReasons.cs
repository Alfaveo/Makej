namespace AppNow.Platform.Packages.Makej.ai;

using System.Collections.Generic;

public static class ShiftReasons
{
    static bool Cs => false;
    static string L(string en, string cs) => en;

    public static string Supplier => "waiting for a supplier or another party";
    public static string Capacity => "not enough people or time";
    public static string Scope => "the assignment or scope changed";
    public static string Dependency => "waits for another task";
    public static string NoTarget => "Enter by how many weeks, or a new due date.";
    public static string Missing => "Choose a reason (a quick choice or your own text).";

    public static string Compose(bool supplier, bool capacity, bool scope, bool dependency, string own)
    {
        var parts = new List<string>();
        if (supplier) parts.Add(Supplier);
        if (capacity) parts.Add(Capacity);
        if (scope) parts.Add(Scope);
        if (dependency) parts.Add(Dependency);
        var head = string.Join("; ", parts);
        if (head.Length > 0) head = char.ToUpper(head[0]) + head.Substring(1);
        var text = (own ?? "").Trim();
        if (head.Length == 0) return text;
        return text.Length == 0 ? head : head + ": " + text;
    }

    public static bool Given(bool supplier, bool capacity, bool scope, bool dependency, string own) =>
        Compose(supplier, capacity, scope, dependency, own).Length > 0;
}
