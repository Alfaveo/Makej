namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

public static class MeetingSummaryText
{
    public static List<string> Paragraphs(string md)
    {
        var list = new List<string>();
        var cur = "";
        void Flush() { if (cur.Trim() != "") list.Add(Clean(cur.Trim())); cur = ""; }
        foreach (var raw in (md ?? "").Replace("\r", "").Split('\n'))
        {
            var l = raw.Trim();
            if (l == "") { Flush(); continue; }
            if (l.StartsWith("**") || l.StartsWith("- ") || l.StartsWith("* ") || l.StartsWith("#") || Regex.IsMatch(l, @"^\d+\.\s")) Flush();
            cur = cur == "" ? l : cur + " " + l;
        }
        Flush();
        return list;
    }

    static string Clean(string s)
    {
        s = Regex.Replace(s, @"^#+\s*", "");
        s = Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1");
        s = Regex.Replace(s, @"(\*\*|__|`)", "");
        s = Regex.Replace(s, @"\\(.)", "$1");
        if (s.StartsWith("- ") || s.StartsWith("* ")) s = "– " + s.Substring(2);
        return s;
    }

    public static string At(Meeting m, int i)
    {
        var p = Paragraphs(m?.Summary);

        return i == 14 && p.Count > 15 ? string.Join(" ", p.Skip(14)) : i < p.Count ? p[i] : "";
    }
}
