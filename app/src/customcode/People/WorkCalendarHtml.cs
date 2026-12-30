namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

public static class WorkCalendarHtml
{
    public const int Months = 12;

    static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    static string L(string en, string cs) => Lang.L(en, cs);
    static CultureInfo Culture => CultureInfo.GetCultureInfo("en-GB");
    static string Hc(decimal h) => Math.Round(h, 1).ToString("0.#", Culture);

    public static string Render(AppDatabase db, IBusinessContext ctx)
    {
        var employee = TenantContext.EmployeeOf(db, ctx);
        if (employee == null) return "";

        var monthStarts = ReportGenerationUtils.GeneratePastMonthStartsInclCurrentMonth(Months).ToArray();
        var from = ReportGenerationUtils.GetFirstDayOfMonth(monthStarts.Last());
        var to = ReportGenerationUtils.GetLastDayOfMonth(monthStarts.First()).AddDays(1);

        var eid = employee.Id;
        var hoursByDay = db.ActivitySet
            .Where(a => a.Employee.Id == eid && a.DateStart >= from && a.DateStart < to)
            .Select(a => new { a.DateStart, a.Hours })
            .ToList()
            .GroupBy(a => a.DateStart.Date)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Hours));

        var last = to.AddDays(-1);
        var vacations = db.VacationSet
            .Where(v => v.Employee.Id == eid && v.DateFrom < to && v.DateTo >= from)
            .ToList()
            .Where(v => v.Kind == null || v.Kind == AbsenceKind.VACATION)
            .ToList();
        var tenant = TenantContext.Current(db, ctx);
        var hFrom = vacations.Select(v => v.DateFrom.Date).Append(from).Min();
        var hTo = vacations.Select(v => v.DateTo.Date).Append(last).Max();
        var holidays = PlanCalendar.Holidays(db, tenant, hFrom, hTo);

        var today = DateTime.Today;
        var sb = new StringBuilder("<div class=\"wc\"><div class=\"wc-card\"><div class=\"wc-scroll\"><table class=\"wc-t\"><thead><tr><th class=\"wc-m\">")
          .Append(E("Month")).Append("</th>");
        for (var d = 1; d <= 31; d++) sb.Append("<th class=\"wc-d\">").Append(d).Append("</th>");
        sb.Append("</tr></thead><tbody>");

        foreach (var month in monthStarts)
        {
            var days = DateTime.DaysInMonth(month.Year, month.Month);
            var name = month.ToString("MMMM yyyy", Culture);
            name = char.ToUpper(name[0], Culture) + name.Substring(1);
            decimal total = 0;
            var vacation = 0;
            var cells = new StringBuilder();
            for (var d = 1; d <= 31; d++)
            {
                if (d > days) { cells.Append("<td class=\"wc-c none\"></td>"); continue; }
                var day = new DateTime(month.Year, month.Month, d);
                var h = hoursByDay.TryGetValue(day, out var v) ? v : 0m;

                var away = vacations.Any(a => Capacity.AbsenceFraction(day, a.DateFrom, a.DateTo, a.Days, holidays) > 0m);
                total += h;
                if (away) vacation++;

                var weekend = PlanCalendar.IsWeekend(day);
                var holiday = holidays.Contains(day);
                var cls = "wc-c";
                if (holiday) cls += " hol";
                else if (weekend) cls += " off";
                if (away) cls += " vac";
                if (day == today) cls += " today";
                string text;

                if (h > 0) text = Hc(h);
                else if (away || weekend || holiday) { text = ""; cls += " zero"; }
                else if (day < today) { text = "–"; cls += " zero"; }
                else { text = ""; cls += " zero"; }
                var tip = day.ToString("ddd d. M.", Culture) + (holiday ? " · " + "holiday" : "") + (away ? " · " + "vacation" : "");
                cells.Append("<td class=\"").Append(cls).Append("\" title=\"").Append(E(tip)).Append("\">")
                  .Append("<span class=\"wc-wd\">").Append(E(day.ToString("ddd", Culture))).Append("</span>")
                  .Append("<span class=\"wc-v\">").Append(E(text)).Append("</span></td>");
            }
            sb.Append("<tr><th class=\"wc-m\" scope=\"row\"><span class=\"wc-mn\">").Append(E(name)).Append("</span>")
              .Append("<span class=\"wc-ms\">").Append(E("worked " + Hc(total) + " h")).Append("</span>");
            if (vacation > 0)
                sb.Append("<span class=\"wc-ms\">").Append(E("vacation " + vacation + " d")).Append("</span>");
            sb.Append("</th>").Append(cells).Append("</tr>");
        }
        sb.Append("</tbody></table></div></div>");

        sb.Append("<div class=\"wc-legend\"><span class=\"wc-dot off\"></span>").Append(E("Weekend"))
          .Append("<span class=\"wc-dot hol\"></span>").Append(E("Holiday"))
          .Append("<span class=\"wc-dot vac\"></span>").Append(E("Vacation")).Append("</div></div>");
        return sb.ToString();
    }

    public const string Css = @"
.wc{--wc-ink:var(--jv-surface-primary-primaryText,#1d2433);--wc-muted:var(--jv-surface-primary-secondaryText,#5b6475);--wc-line:var(--jv-component-layout-borderColor,#e7e9ee);--wc-card:var(--jv-component-layout-surface-background,#ffffff);--wc-soft:var(--jv-color-secondary-main,#f2f4f7);--wc-pri:var(--jv-color-primary-main,#c2410c);--wc-info:var(--jv-color-info-main,#2563eb);--wc-hol:#8b5cf6;--wc-small:.75rem;--wc-radius:var(--jv-component-layout-borderRadius,.75rem);--wc-rowline:var(--jv-component-datagrid-row-borderColor,#eef0f3);--wc-hover:var(--jv-component-datagrid-row-hoverBackground,#f6f8fb);--wc-pv:var(--jv-component-datagrid-cell-paddingVertical,.5rem);--wc-ph:var(--jv-component-datagrid-cell-paddingHorizontal,1rem);font-family:inherit;font-size:var(--jv-component-datagrid-fontSize,.875rem);color:var(--jv-component-datagrid-color,var(--wc-ink))}
.wc-card{border-radius:var(--wc-radius);background:var(--wc-card);box-shadow:var(--jv-component-layout-surface-boxShadow,0 1px 3px 0 rgb(16 24 40 / 0.06),0 1px 2px -1px rgb(16 24 40 / 0.04));overflow:hidden}
.wc-scroll{overflow-x:auto;-webkit-overflow-scrolling:touch}
.wc-t{border-collapse:collapse;width:100%;font-variant-numeric:tabular-nums}
.wc-t th,.wc-t td{padding:0;border-top:1px solid var(--wc-rowline);font-weight:normal;text-align:center;white-space:nowrap}
.wc-t thead th{border-top:0;font-size:var(--wc-small);color:var(--wc-muted);padding:6px 2px}
.wc-t tbody tr:hover>*{background:var(--wc-hover)}
.wc-t tbody tr:hover>.wc-c.off{background:color-mix(in srgb,var(--wc-soft) 100%,var(--wc-ink) 5%)}
.wc-t tbody tr:hover>.wc-c.hol{background:color-mix(in srgb,var(--wc-hol) 14%,transparent)}
.wc-t tbody tr:hover>.wc-c.vac{background:color-mix(in srgb,var(--wc-info) 20%,transparent)}
.wc-t .wc-m{position:sticky;left:0;z-index:1;background:var(--wc-card);text-align:left;vertical-align:middle;padding:var(--wc-pv) 12px var(--wc-pv) var(--wc-ph);color:var(--wc-ink);min-width:9rem}
.wc-mn{display:block;font-size:inherit;font-weight:normal;line-height:1.3}
.wc-ms{display:block;font-size:var(--wc-small);line-height:1.35;color:var(--wc-muted)}
.wc-t thead .wc-m{color:var(--wc-muted)}
.wc-t .wc-d{min-width:2.75rem}

.wc-t td.wc-c{min-width:2.75rem;height:3.25rem;padding:6px 6px;vertical-align:middle;box-sizing:border-box}
.wc-c.off{background:var(--wc-soft)}
.wc-c.hol{background:rgba(139,92,246,.08);background:color-mix(in srgb,var(--wc-hol) 9%,transparent)}
.wc-c.none{background:transparent}
.wc-c.vac{background:rgba(37,99,235,.13);background:color-mix(in srgb,var(--wc-info) 14%,transparent)}
.wc-legend{display:flex;flex-wrap:wrap;align-items:center;gap:4px 6px;margin-top:8px;font-size:var(--wc-small);color:var(--wc-muted)}
.wc-dot{display:inline-block;width:10px;height:10px;border-radius:999px;margin-left:8px}
.wc-dot:first-child{margin-left:0}
.wc-dot.off{background:var(--wc-soft);box-shadow:inset 0 0 0 1px var(--wc-line)}
.wc-dot.hol{background:rgba(139,92,246,.3);background:color-mix(in srgb,var(--wc-hol) 30%,transparent)}
.wc-dot.vac{background:rgba(37,99,235,.4);background:color-mix(in srgb,var(--wc-info) 40%,transparent)}
.wc-wd{display:block;font-size:.625rem;line-height:1.1;margin-bottom:4px;color:var(--wc-muted);opacity:.7;text-transform:lowercase}
.wc-v{display:block;font-size:.8125rem;font-weight:normal;line-height:1.3;min-height:1.3em}
.wc-c.zero .wc-v{color:var(--wc-muted);opacity:.5}
.wc-c.today{box-shadow:inset 0 0 0 2px var(--wc-pri);border-radius:4px}
.wc-c.today .wc-wd{color:var(--wc-pri);opacity:1}
";
}
