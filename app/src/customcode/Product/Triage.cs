namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;

public static class CaseSummary
{
    public const string PromptCode = "PROJECT_SUMMARY";
    public const string ToolName = "project_summary";
    public const string Schema = "{\"type\":\"object\",\"required\":[\"scope\",\"outOfScope\",\"acceptanceCriteria\",\"questions\"],\"properties\":{"
        + "\"scope\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},\"outOfScope\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},"
        + "\"acceptanceCriteria\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},\"questions\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}}}";
    private const int KbLimit = 60000;

    public sealed class Answer
    {
        public List<string> Scope = new List<string>();
        public List<string> OutOfScope = new List<string>();
        public List<string> AcceptanceCriteria = new List<string>();
        public List<string> Questions = new List<string>();
    }

    public static AiService.Result Generate(AppDatabase db, Case project)
    {
        if (project == null) throw new BusinessException("No project.");
        if (string.IsNullOrWhiteSpace(project.OriginalRequest))
            throw new BusinessException($"The original request of {WorkItemInbox.ProjectLabel(project)} is empty.");
        var tenant = Scope.TenantOf(db, project);
        var result = AiService.Call(db, tenant, PromptCode, Values(db, project), project, ToolName,
            "Summarise the request: its scope, what is out of scope, the acceptance criteria and the open questions, in the customer's language.", Schema, 90);
        if (!result.Ok) throw AiService.Failure(result);
        var a = Parse(result.Json);

        project.Summary = Html("Scope", a.Scope) + Html("Out of scope", a.OutOfScope) + Html("Questions", a.Questions);

        project.AcceptanceCriteria = ListHtml(a.AcceptanceCriteria);
        return result;
    }

    public static Dictionary<string, string> Values(AppDatabase db, Case p)
    {
        var app = p.Product;
        var kb = "";
        if (app != null && app.InternalKB != null && app.InternalKB.HasAnyRevision())
            kb = AiService.Cut(Encoding.UTF8.GetString(app.InternalKB.GetLatestRevision().Content), KbLimit);
        return new Dictionary<string, string>
        {
            ["request"] = WorkItemInbox.Plain(p.OriginalRequest ?? "", 12000),
            ["kb"] = kb,
            ["application"] = app?.Name ?? "",
            ["company"] = p.Company?.Name ?? "",
            ["language"] = "english",
            ["number"] = p.Number ?? "",
            ["project"] = p.Name ?? "",
        };
    }

    public static Answer Parse(string json)
    {
        var a = new Answer();
        if (string.IsNullOrWhiteSpace(json)) return a;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return a;
        a.Scope = List(root, "scope");
        a.OutOfScope = List(root, "outOfScope");
        a.AcceptanceCriteria = List(root, "acceptanceCriteria");
        a.Questions = List(root, "questions");
        return a;
    }

    private static List<string> List(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => (x.GetString() ?? "").Trim()).Where(x => x != "").ToList() : new List<string>();

    public static string Html(string title, List<string> items)
    {
        if (items == null || items.Count == 0) return "";
        return "<b>" + WebUtility.HtmlEncode(title) + ":</b><br>\n" + ListHtml(items);
    }

    public static string ListHtml(List<string> items)
    {
        if (items == null || items.Count == 0) return "";
        var sb = new StringBuilder("<ul>\n");
        foreach (var item in items) sb.Append("<li>").Append(WebUtility.HtmlEncode(item)).Append("</li>\n");
        sb.Append("</ul>\n");
        return sb.ToString();
    }
}

public static class BusinessSummary
{
    public const string PromptCode = "BUSINESS_SUMMARY";
    public const string ToolName = "business_summary";
    public const string Schema = "{\"type\":\"object\",\"required\":[\"text\"],\"properties\":{\"text\":{\"type\":\"string\"}}}";

    public static AiService.Result Generate(AppDatabase db, Case project)
    {
        if (project == null) throw new BusinessException("No project.");
        if (string.IsNullOrWhiteSpace(WorkItemInbox.Plain(project.OriginalRequest ?? "", 10)) && string.IsNullOrWhiteSpace(WorkItemInbox.Plain(project.Summary ?? "", 10)))
            throw new BusinessException($"{WorkItemInbox.ProjectLabel(project)} has neither an original request nor a summary to write from.");
        var tenant = Scope.TenantOf(db, project);
        var result = AiService.Call(db, tenant, PromptCode, Values(db, project), project, ToolName,
            "Write the intro of the offer mail: the customer's problem and what the work brings them, in the customer's language.", Schema, 60);
        if (!result.Ok) throw AiService.Failure(result);
        var text = Parse(result.Json);
        if (text == "") throw new BusinessException("The AI returned no business summary.");
        project.BusinessSummary = Text(text);
        return result;
    }

    public static void Prefill(AppDatabase db, Case project)
    {
        if (project == null) return;
        var tenant = Scope.TenantOf(db, project);
        var label = WorkItemInbox.ProjectLabel(project);
        if (Empty(project.Summary) && !Empty(project.OriginalRequest) && AiService.IsConfigured(db, tenant, CaseSummary.PromptCode))
        {
            var criteria = project.AcceptanceCriteria;
            try
            {
                CaseSummary.Generate(db, project);
                if (!Empty(criteria)) project.AcceptanceCriteria = criteria;
            }
            catch (Exception ex) { App.Log.Warning($"[CaseSummary] {label}: {ex.Message}"); }
        }
        if (Empty(project.BusinessSummary) && !(Empty(project.OriginalRequest) && Empty(project.Summary)) && AiService.IsConfigured(db, tenant, PromptCode))
        {
            try { Generate(db, project); }
            catch (Exception ex) { App.Log.Warning($"[BusinessSummary] {label}: {ex.Message}"); }
        }
    }

    private static bool Empty(string html) => string.IsNullOrWhiteSpace(WorkItemInbox.Plain(html ?? "", 10));

    public static Dictionary<string, string> Values(AppDatabase db, Case p)
    {
        var app = p.Product;
        return new Dictionary<string, string>
        {
            ["number"] = p.Number ?? "",
            ["project"] = p.Name ?? "",
            ["application"] = app?.Name ?? "",
            ["goals"] = WorkItemInbox.Plain(app?.Goals ?? "", 2000),
            ["company"] = p.Company?.Name ?? "",
            ["language"] = "english",
            ["kind"] = p.Kind?.Code ?? "",
            ["billing"] = Billing.LegacyCode(p),
            ["hours"] = p.EstimatedHours.ToString("0.##", CultureInfo.InvariantCulture),
            ["request"] = WorkItemInbox.Plain(p.OriginalRequest ?? "", 8000),
            ["summary"] = WorkItemInbox.Plain(p.Summary ?? "", 4000),
            ["acceptance"] = WorkItemInbox.Plain(p.AcceptanceCriteria ?? "", 2000),
        };
    }

    public static string Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("text", out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
    }

    public static string Text(string text) => string.Join("\n\n", Paragraphs(text));

    public static string MailHtml(string markdown) =>
        string.Join("", Paragraphs(markdown).Select(x => "<p style=\"margin:0 0 10px\">" + Bold(WebUtility.HtmlEncode(x)).Replace("\n", "<br>") + "</p>"));

    private static IEnumerable<string> Paragraphs(string text) =>
        (text ?? "").Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x != "");

    private static string Bold(string encoded)
    {
        var parts = encoded.Split(new[] { "**" }, StringSplitOptions.None);
        if (parts.Length < 3) return encoded;
        var sb = new StringBuilder(parts[0]);
        for (var i = 1; i < parts.Length; i++) sb.Append(i % 2 == 1 && i < parts.Length - 1 ? "<b>" : (i % 2 == 0 ? "</b>" : "**")).Append(parts[i]);
        return sb.ToString();
    }
}
