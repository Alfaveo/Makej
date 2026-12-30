namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public static class FlowErpLabour
{
    public const string Path = "api/v1-labour-costs";
    private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public sealed class Line
    {
        [JsonPropertyName("saleId")] public string SaleId { get; set; }
        [JsonPropertyName("orderId")] public string OrderId { get; set; }
        [JsonPropertyName("hours")] public decimal Hours { get; set; }
        [JsonPropertyName("cost")] public decimal Cost { get; set; }
        [JsonPropertyName("currency")] public string Currency { get; set; }
    }

    public sealed class Report
    {
        [JsonPropertyName("month")] public string Month { get; set; }
        [JsonPropertyName("replace")] public bool Replace { get; set; } = true;
        [JsonPropertyName("lines")] public List<Line> Lines { get; set; } = new List<Line>();
    }

    public sealed class Target
    {
        public string Url;
        public string Key;
        public List<Tenant> Tenants = new List<Tenant>();
        public string Label => string.Join(", ", Tenants.Select(t => t?.Code ?? "instance"));
    }

    public static string SendRecent(AppDatabase db, DateTime today)
    {
        var month = new DateTime(today.Year, today.Month, 1);
        var results = new List<string> { Send(db, month) };
        if (today.Day <= 5) results.Add(Send(db, month.AddMonths(-1)));
        return string.Join(" | ", results);
    }

    public static List<Target> Targets(AppDatabase db)
    {
        var tenants = db.TenantSet.Where(t => t.Active).ToList();
        var targets = new List<Target>();
        foreach (var tenant in tenants)
        {
            var (enabled, url, key) = FlowErpApiClient.Target(tenant);
            if (!enabled || string.IsNullOrWhiteSpace(url)) continue;
            if (!TenantModules.On(tenant, TenantModule.Billing)) continue;
            var target = targets.FirstOrDefault(t => Same(t.Url, url) && t.Key == (key ?? ""));
            if (target == null) targets.Add(target = new Target { Url = url.TrimEnd('/'), Key = key ?? "" });
            target.Tenants.Add(tenant);
        }
        return targets;
    }

    private static bool Same(string a, string b) => string.Equals((a ?? "").TrimEnd('/'), (b ?? "").TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    public static Report ReportOf(AppDatabase db, IEnumerable<Tenant> tenants, DateTime month)
    {
        var from = new DateTime(month.Year, month.Month, 1);
        var to = from.AddMonths(1);
        var employee = EmployeeType.EMPLOYEE;
        var running = ActivityStatus.START;
        var activities = new Dictionary<Guid, Activity>();
        foreach (var tenant in tenants)
        {
            var set = Scope.TenantActivities(db, tenant, db.ActivitySet);
            foreach (var a in set.Where(a => a.DateStart >= from && a.DateStart < to && a.ActivityStatus != running && a.Employee.EmployeeType == employee).ToList())
                activities[a.Id] = a;
        }
        var lines = activities.Values
            .Select(a => new
            {
                Sale = NonEmpty(a.Product?.FlowErpSaleId) ?? NonEmpty(a.Case?.Product?.FlowErpSaleId),
                Order = NonEmpty(a.Case?.FlowERPOrderID),
                Currency = a.CostCurrency?.Code ?? "CZK",
                a.Hours,
                Cost = DeveloperRate.CostOf(a),
            })
            .Where(x => x.Sale != null || x.Order != null)
            .GroupBy(x => (Sale: x.Sale ?? "", Order: x.Sale != null ? "" : x.Order, x.Currency))
            .Select(g => new Line
            {
                SaleId = g.Key.Sale == "" ? null : g.Key.Sale,
                OrderId = g.Key.Sale == "" ? g.Key.Order : null,
                Hours = g.Sum(x => x.Hours),
                Cost = Math.Round(g.Sum(x => x.Cost), 2),
                Currency = g.Key.Currency,
            })
            .OrderBy(l => l.SaleId ?? l.OrderId)
            .ToList();
        return new Report { Month = from.ToString("yyyy-MM"), Replace = true, Lines = lines };
    }

    private static string NonEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static string BodyOf(Report report) => JsonSerializer.Serialize(report, Json);

    public static string Send(AppDatabase db, DateTime month)
    {
        var results = new List<string>();
        foreach (var target in Targets(db))
        {
            var report = ReportOf(db, target.Tenants, month);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, target.Url + "/" + Path)
                {
                    Content = new StringContent(BodyOf(report), Encoding.UTF8, "application/json"),
                };
                request.Headers.Add(ApiAuth.Header, target.Key);
                using var response = Http.Send(request);
                var text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                var line = $"{target.Label} {report.Month}: {report.Lines.Count} case(s), {report.Lines.Sum(l => l.Hours):0.##} h -> {(int)response.StatusCode} {Summary(text)}";
                if (!response.IsSuccessStatusCode) App.Log.Warning("[FlowERP own work] " + line);
                results.Add(line);
            }
            catch (Exception ex)
            {
                var line = $"{target.Label} {report.Month}: not sent - {ex.Message}";
                App.Log.Warning("[FlowERP own work] " + line);
                results.Add(line);
            }
        }
        var all = results.Count == 0 ? $"{month:yyyy-MM}: no tenant with FlowERP." : string.Join(" | ", results);
        App.Log.Info("[FlowERP own work] " + all);
        return all;
    }

    public static string Summary(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Cut(text);
            var ok = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
            if (!root.TryGetProperty("result", out var r) || r.ValueKind != JsonValueKind.Object)
                return (ok ? "ok" : "refused") + (root.TryGetProperty("message", out var m) ? ": " + m.ToString() : "");
            string P(string name) => r.TryGetProperty(name, out var v) ? v.ToString() : "";
            var problems = r.TryGetProperty("Problems", out var pr) && pr.ValueKind == JsonValueKind.Array ? pr.EnumerateArray().Select(x => x.ToString()).ToList() : new List<string>();
            if (P("Skipped") == "True" || P("Skipped") == "true") return "skipped: FlowERP has the own-work intake off (Settings > Finance)";
            return $"booked {P("Booked")}, removed {P("Removed")}" + (problems.Count > 0 ? $", problems: {string.Join("; ", problems.Take(5))}" : "") + (P("Message") != "" ? $" ({P("Message")})" : "");
        }
        catch (JsonException) { return Cut(text); }
    }

    private static string Cut(string s) => (s ?? "").Length > 300 ? s.Substring(0, 300) : s ?? "";
}
