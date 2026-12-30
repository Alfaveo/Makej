namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class PersonalNotes
{
    public static PersonalNote Mine(AppDatabase db, IBusinessContext ctx, Case c)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        if (me == null || c == null) return null;
        var cid = c.Id; var eid = me.Id;
        return db.PersonalNoteSet.FirstOrDefault(n => n.Case != null && n.Case.Id == cid && n.Employee.Id == eid && n.AboutEmployee == null && n.AboutContact == null);
    }

    public static PersonalNote MineAbout(AppDatabase db, IBusinessContext ctx, Employee person)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        if (me == null || person == null) return null;
        var pid = person.Id; var eid = me.Id;
        return db.PersonalNoteSet.FirstOrDefault(n => n.AboutEmployee != null && n.AboutEmployee.Id == pid && n.Employee.Id == eid && n.Case == null);
    }

    public static PersonalNote MineAbout(AppDatabase db, IBusinessContext ctx, Contact contact)
    {
        var me = TenantContext.EmployeeOf(db, ctx);
        if (me == null || contact == null) return null;
        var kid = contact.Id; var eid = me.Id;
        return db.PersonalNoteSet.FirstOrDefault(n => n.AboutContact != null && n.AboutContact.Id == kid && n.Employee.Id == eid && n.Case == null);
    }

    public static string TextOn(AppDatabase db, IBusinessContext ctx, WorkItem w) => PersonalTasks.Of(db, ctx, w)?.MyNote ?? "";

    public static bool CanWriteOn(AppDatabase db, IBusinessContext ctx, WorkItem w) =>
        w != null && TenantContext.EmployeeOf(db, ctx) != null && Scope.CanView(db, ctx, w) && !Access.IsExternal(db, ctx) && Access.CanWrite(db, ctx);

    public static void SaveOn(AppDatabase db, IBusinessContext ctx, WorkItem w, string text)
    {
        if (!CanWriteOn(db, ctx, w)) throw new BusinessException("You cannot write notes on this task.");
        PersonalTasks.EnsureRow(db, ctx, w).MyNote = text ?? "";
    }

    public static void AppendOn(AppDatabase db, IBusinessContext ctx, WorkItem w, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var current = (TextOn(db, ctx, w) ?? "").Trim();
        SaveOn(db, ctx, w, current == "" ? line.Trim() : current + "\n" + line.Trim());
    }

    public static string Text(AppDatabase db, IBusinessContext ctx, Case c) => Mine(db, ctx, c)?.Text ?? "";
    public static string TextAbout(AppDatabase db, IBusinessContext ctx, Employee person) => MineAbout(db, ctx, person)?.Text ?? "";
    public static string TextAbout(AppDatabase db, IBusinessContext ctx, Contact contact) => MineAbout(db, ctx, contact)?.Text ?? "";
    public static string BriefingAbout(AppDatabase db, IBusinessContext ctx, Employee person) => MineAbout(db, ctx, person)?.Briefing ?? "";

    public static bool CanWrite(AppDatabase db, IBusinessContext ctx, Case c) =>
        c != null && TenantContext.EmployeeOf(db, ctx) != null && Scope.CanView(db, ctx, c) && !Access.IsExternal(db, ctx) && Access.CanWrite(db, ctx);

    public static bool CanWriteAbout(AppDatabase db, IBusinessContext ctx, Employee person) =>
        person != null && TenantContext.EmployeeOf(db, ctx) != null && Scope.CanViewEmployee(db, ctx, person) && !Access.IsExternal(db, ctx) && Access.CanWrite(db, ctx);

    public static void Save(AppDatabase db, IBusinessContext ctx, Case c, string text)
    {
        if (!CanWrite(db, ctx, c)) throw new BusinessException("You cannot write notes on this project.");
        var n = Mine(db, ctx, c) ?? db.PersonalNoteSet.Add(new PersonalNote { Case = c, Employee = TenantContext.EmployeeOf(db, ctx), Tenant = c.Tenant, Text = "", Briefing = "" });
        n.Text = text ?? "";
    }

    public static void Append(AppDatabase db, IBusinessContext ctx, Case c, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var current = (Text(db, ctx, c) ?? "").Trim();
        var next = current == "" ? line.Trim() : current + "\n" + line.Trim();
        Save(db, ctx, c, next);
    }

    public static void SaveAbout(AppDatabase db, IBusinessContext ctx, Employee person, string text)
    {
        if (!CanWriteAbout(db, ctx, person)) throw new BusinessException("You cannot write notes about this person.");
        var tenant = TenantContext.Current(db, ctx);
        var n = MineAbout(db, ctx, person) ?? db.PersonalNoteSet.Add(new PersonalNote { AboutEmployee = person, Employee = TenantContext.EmployeeOf(db, ctx), Tenant = tenant, Text = "", Briefing = "" });
        n.Text = text ?? "";
    }

    public static void SaveBriefing(AppDatabase db, IBusinessContext ctx, Employee person, string briefing)
    {
        if (!CanWriteAbout(db, ctx, person)) throw new BusinessException("You cannot prepare a briefing for this person.");
        var tenant = TenantContext.Current(db, ctx);
        var n = MineAbout(db, ctx, person) ?? db.PersonalNoteSet.Add(new PersonalNote { AboutEmployee = person, Employee = TenantContext.EmployeeOf(db, ctx), Tenant = tenant, Text = "", Briefing = "" });
        n.Briefing = briefing ?? "";
        n.BriefingAt = DateTime.Now;
    }

    public static bool HasBriefing(AppDatabase db, IBusinessContext ctx, Employee person) =>
        !string.IsNullOrWhiteSpace(MineAbout(db, ctx, person)?.Briefing);

    public static string BriefingSubtitle(AppDatabase db, IBusinessContext ctx, Employee person)
    {
        var n = MineAbout(db, ctx, person);
        if (n == null || !n.BriefingAt.HasValue) return "Only you see this briefing.";
        return $"Prepared {Lang.Stamp(n.BriefingAt.Value)} · only you see it";
    }

    public static List<string> LinesOf(string raw)
    {
        var list = new List<string>();
        foreach (var l in (raw ?? "").Replace("\r", "").Split('\n'))
        {
            var t = l.Trim();
            if (t != "") list.Add(t);
        }
        return list;
    }

    public static string NoteLine(AppDatabase db, IBusinessContext ctx, Case c, int i)
    {
        var lines = LinesOf(Text(db, ctx, c));
        return i < lines.Count ? lines[i] : "";
    }

    public static string PersonNoteLine(AppDatabase db, IBusinessContext ctx, Employee person, int i)
    {
        var lines = LinesOf(TextAbout(db, ctx, person));
        return i < lines.Count ? lines[i] : "";
    }

    public static List<(string Text, bool Heading)> BriefingLines(AppDatabase db, IBusinessContext ctx, Employee person)
    {
        var list = new List<(string, bool)>();
        var raw = MineAbout(db, ctx, person)?.Briefing ?? "";
        foreach (var line in raw.Replace("\r", "").Split('\n'))
        {
            var l = line.Trim();
            if (l == "") continue;
            var heading = l.StartsWith("### ") || l.StartsWith("## ") || (l.StartsWith("**") && l.EndsWith("**"));
            l = System.Text.RegularExpressions.Regex.Replace(l, @"^#+\s*", "");
            l = System.Text.RegularExpressions.Regex.Replace(l, @"(\*\*|__|`)", "");
            if (l.StartsWith("- ") || l.StartsWith("* ")) l = "– " + l.Substring(2);
            list.Add((l, heading));
        }
        return list;
    }

    public static string BriefingLine(AppDatabase db, IBusinessContext ctx, Employee person, int i, bool heading)
    {
        var lines = BriefingLines(db, ctx, person);
        return i < lines.Count && lines[i].Heading == heading ? lines[i].Text : "";
    }
}
