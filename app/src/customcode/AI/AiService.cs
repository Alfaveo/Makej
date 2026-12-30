namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

public partial class AiModel : ITenantOwned { }
public partial class AiPrompt : ITenantOwned { }
public partial class AiCallLog : ITenantOwned { }

public static class AiService
{
    public const string Anthropic = "ANTHROPIC";
    public const string OpenAi = "OPENAI";

    public const string Gemini = "GEMINI";

    public static string Friendly(Result r)
    {
        if (r != null && !string.IsNullOrWhiteSpace(r.Error)) App.Log.Warning("[AI] " + Cut(r.Error, 500));
        return r != null && !r.Configured ? App.Translations.AiNotSetUp : App.Translations.AiUnavailable;
    }

    public static BusinessException Failure(Result r) => new BusinessException(Friendly(r));

    public sealed class Result
    {
        public bool Ok;

        public string Text = "";

        public string Json = "";
        public string Error = "";
        public bool Configured = true;
        public AiCallLog Log;

        public string FinishReason = "";

        public bool Truncated;

        public AiModel Model;
        public bool UsedBackup;
    }

    public static AiPrompt PromptOf(AppDatabase db, Tenant tenant, string code)
    {
        if (tenant == null) return null;
        var tid = tenant.Id;
        return db.AiPromptSet.FirstOrDefault(p => p.Code == code && p.Active && p.Tenant.Id == tid);
    }

    public static bool IsConfigured(AppDatabase db, Tenant tenant, string code)
    {

        PlanPrompts.Upgrade(db, tenant, code);
        var prompt = PromptOf(db, tenant, code) ?? PlanPrompts.EnsureDefault(db, tenant, code);
        return prompt != null && ModelOf(db, tenant, prompt) != null;
    }

    public static AiModel ModelOf(AppDatabase db, Tenant tenant, AiPrompt prompt)
    {
        if (prompt?.Model != null && prompt.Model.Active) return prompt.Model;
        if (tenant == null) return null;
        var tid = tenant.Id;
        return db.AiModelSet.FirstOrDefault(m => m.Active && m.Tenant.Id == tid);
    }

    public static string Render(string template, IDictionary<string, string> values)
    {
        var text = template ?? "";
        foreach (var kv in values ?? new Dictionary<string, string>())
            text = text.Replace("{{" + kv.Key + "}}", kv.Value ?? "");
        return text;
    }

    public static Result Call(AppDatabase db, Tenant tenant, string code, IDictionary<string, string> values, Case project = null,
        string toolName = null, string toolDescription = null, string toolSchema = null, int timeoutSeconds = 0, byte[] audio = null, string audioFormat = null,
        bool allowTruncated = false, string reasoningEffort = null, string userSuffix = null)
    {

        PlanPrompts.Upgrade(db, tenant, code);
        var prompt = PromptOf(db, tenant, code) ?? PlanPrompts.EnsureDefault(db, tenant, code);
        var model = prompt == null ? null : ModelOf(db, tenant, prompt);
        if (prompt == null || model == null)
            return new Result { Ok = false, Configured = false, Error = $"AI prompt {code} is not configured (AI prompts / AI models)." };
        var r = CallOnce(db, tenant, code, prompt, model, values, project, toolName, toolDescription, toolSchema, timeoutSeconds, audio, audioFormat, allowTruncated, reasoningEffort, userSuffix);
        var backup = model.BackupModel;
        if (!r.Ok && r.Log != null && r.Log.Status == "ERROR" && backup != null && backup.Active && backup.Id != model.Id)
        {
            App.Log.Warning($"[AI] {code}: {model.Name} failed ({Cut(r.Error, 200)}) - retrying once on the backup model {backup.Name}.");
            var b = CallOnce(db, tenant, code, prompt, backup, values, project, toolName, toolDescription, toolSchema, timeoutSeconds, audio, audioFormat, allowTruncated, reasoningEffort, userSuffix);
            b.UsedBackup = true;
            if (!b.Ok) b.Error = $"{r.Error} | backup {backup.Name}: {b.Error}";
            return b;
        }
        return r;
    }

    static Result CallOnce(AppDatabase db, Tenant tenant, string code, AiPrompt prompt, AiModel model, IDictionary<string, string> values, Case project,
        string toolName, string toolDescription, string toolSchema, int timeoutSeconds, byte[] audio, string audioFormat,
        bool allowTruncated, string reasoningEffort, string userSuffix)
    {
        var system = Render(prompt.SystemPrompt, values);
        var user = Render(prompt.UserTemplate, values) + (userSuffix ?? "");
        var provider = string.IsNullOrWhiteSpace(model.Provider) ? Anthropic : model.Provider.Trim().ToUpperInvariant();
        var endpoint = (model.Endpoint ?? "").Trim();
        if (endpoint == "") endpoint = provider == Anthropic ? "https://api.anthropic.com/v1/messages"
            : provider == Gemini ? "https://generativelanguage.googleapis.com/v1beta" : "";

        var log = db.AiCallLogSet.Add(new AiCallLog
        {
            Tenant = tenant,
            Case = project,
            Prompt = prompt,
            Model = model,
            PromptCode = code,
            ModelName = model.ModelName ?? "",
            Endpoint = endpoint,
            Request = "",
            Response = "",
            Status = "STARTED",
            Error = "",
        });
        var result = new Result { Log = log, Model = model };
        var watch = Stopwatch.StartNew();
        try
        {
            if (endpoint == "")
                throw new BusinessException($"AI model '{model.Name}' has no endpoint.");
            var why = RefusedLocally(endpoint);
            if (why != null)
            {
                log.Status = "REFUSED";
                log.Error = why;
                result.Error = why;
                App.Log.Warning($"[AI] {code}: {why}");
                return result;
            }

            var maxTokens = model.MaxTokens > 0 ? model.MaxTokens : 2048;
            var timeout = TimeSpan.FromSeconds(timeoutSeconds > 0 ? timeoutSeconds : 90);
            if (provider == Gemini)
            {

                var baseUrl = endpoint.TrimEnd('/');
                var i = baseUrl.IndexOf("/models/", StringComparison.OrdinalIgnoreCase);
                if (i >= 0) baseUrl = baseUrl.Substring(0, i);
                var modelName = (model.ModelName ?? "").Trim();
                if (modelName.StartsWith("gemini/", StringComparison.OrdinalIgnoreCase)) modelName = modelName.Substring(7);
                var url = baseUrl + "/models/" + modelName + ":generateContent";
                var parts = new JsonArray(new JsonObject { ["text"] = user });
                var mime = audioFormat != null && audioFormat.Contains('/') ? audioFormat : "audio/" + (audioFormat ?? "mp3");
                var uploaded = false;
                if (audio != null && audio.Length > GeminiFiles.InlineLimitBytes)
                {

                    var uri = GeminiFiles.Upload(baseUrl, KeyOf(model), audio, mime, code, timeout);
                    parts.Add(new JsonObject { ["file_data"] = new JsonObject { ["mime_type"] = mime, ["file_uri"] = uri } });
                    uploaded = true;
                }
                else if (audio != null && audio.Length > 0)
                    parts.Add(new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = mime, ["data"] = Convert.ToBase64String(audio) } });
                var generation = new JsonObject { ["maxOutputTokens"] = maxTokens };
                if (!string.IsNullOrWhiteSpace(toolSchema)) generation["responseMimeType"] = "application/json";
                var payload = new JsonObject
                {
                    ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = parts }),
                    ["generationConfig"] = generation,
                };
                if (!string.IsNullOrWhiteSpace(system)) payload["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) };
                var body = payload.ToJsonString();
                log.Request = Cut(audio != null && !uploaded ? body.Replace(Convert.ToBase64String(audio), $"<audio {audio.Length} B>") : body, 20000);
                using var http = new HttpClient { Timeout = timeout < TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : timeout };
                using var request = new HttpRequestMessage(HttpMethod.Post, url);
                request.Headers.Add("x-goog-api-key", KeyOf(model));
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = http.Send(request);
                var answer = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                log.Response = Cut(answer, 20000);
                if (!response.IsSuccessStatusCode)
                    throw new BusinessException($"{provider} answered {(int)response.StatusCode}: {Cut(answer, 300)}");
                using var doc = JsonDocument.Parse(answer);
                var root = doc.RootElement;
                var texts = new List<string>();
                if (root.TryGetProperty("candidates", out var cands) && cands.ValueKind == JsonValueKind.Array && cands.GetArrayLength() > 0)
                {
                    var cand = cands[0];
                    if (cand.TryGetProperty("finishReason", out var fr)) result.FinishReason = fr.GetString() ?? "";
                    result.Truncated = result.FinishReason == "MAX_TOKENS";
                    if (cand.TryGetProperty("content", out var cc) && cc.TryGetProperty("parts", out var ps) && ps.ValueKind == JsonValueKind.Array)
                        foreach (var part in ps.EnumerateArray())
                        {
                            if (part.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True) continue;
                            if (part.TryGetProperty("text", out var tx)) texts.Add(tx.GetString());
                        }
                }
                result.Text = string.Join("", texts).Trim();
                if (!string.IsNullOrWhiteSpace(toolSchema)) result.Json = AiGatewayClient.ExtractJsonObject(result.Text);
                if (root.TryGetProperty("usageMetadata", out var um))
                {
                    if (um.TryGetProperty("promptTokenCount", out var pt) && pt.ValueKind == JsonValueKind.Number) log.InputTokens = pt.GetInt64();
                    if (um.TryGetProperty("candidatesTokenCount", out var ct) && ct.ValueKind == JsonValueKind.Number) log.OutputTokens = ct.GetInt64();
                }
                if (result.Truncated && !allowTruncated) throw new BusinessException("The answer was cut off (MAX_TOKENS).");
                if (result.Text == "") throw new BusinessException($"{provider} gave no text (finishReason={result.FinishReason}).");
            }
            else if (provider != Anthropic)
            {

                var gw = AiGatewayClient.Chat(new AiGatewayClient.ChatRequest
                {
                    BaseUrl = endpoint,
                    ApiKey = KeyOf(model),
                    Model = model.ModelName ?? "",
                    SystemPrompt = system,
                    UserText = user,
                    MaxTokens = (int)Math.Min(maxTokens, int.MaxValue),
                    Tags = AiGatewayClient.Tags(code, model.ModelName, tenant?.Code),
                    ToolName = string.IsNullOrWhiteSpace(toolSchema) ? null : toolName,
                    ToolDescription = toolDescription,
                    ToolSchema = toolSchema,
                    Timeout = timeout,
                    Audio = audio,
                    AudioFormat = audioFormat,
                    ThrowOnTruncation = !allowTruncated,
                    ReasoningEffort = reasoningEffort,
                    MinUsableChars = audio != null ? 8 : 0,
                    LowEffortOnRetry = audio != null,
                });
                result.FinishReason = gw.FinishReason ?? "";
                result.Truncated = AiGatewayClient.ClassifyFinish(gw.FinishReason, gw.Text) == AiGatewayClient.FinishOutcome.Truncated;
                log.Request = Cut(gw.RequestJson, 20000);
                log.Response = Cut(gw.ResponseBody, 20000);
                result.Text = (gw.Text ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(toolSchema)) result.Json = gw.ToolArguments.Length > 0 ? gw.ToolArguments : AiGatewayClient.ExtractJsonObject(gw.Text);
                if (gw.InputTokens.HasValue) log.InputTokens = gw.InputTokens.Value;
                if (gw.OutputTokens.HasValue) log.OutputTokens = gw.OutputTokens.Value;
                log.Cost = gw.Cost ?? 0m;
                if (AiGatewayClient.IsRefusal(gw))
                    throw new BusinessException($"The model declined the request (finish_reason={gw.FinishReason ?? "n/a"})" + (gw.Refusal.Length > 0 ? ": " + Cut(gw.Refusal, 300) : "."));
            }
            else
            {

                using var http = new HttpClient { Timeout = timeout < TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : timeout };
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Headers.Add("x-api-key", KeyOf(model));
                request.Headers.Add("anthropic-version", "2023-06-01");
                var payload = new JsonObject
                {
                    ["model"] = model.ModelName ?? "",
                    ["max_tokens"] = maxTokens,
                    ["system"] = string.IsNullOrWhiteSpace(toolName) || string.IsNullOrWhiteSpace(toolSchema)
                        ? system
                        : system + "\n\nAnswer only by calling the tool " + toolName + " once, with the complete answer as its input.",
                    ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user }),
                };
                if (!string.IsNullOrWhiteSpace(toolName) && !string.IsNullOrWhiteSpace(toolSchema))
                {
                    payload["tools"] = new JsonArray(new JsonObject { ["name"] = toolName, ["description"] = toolDescription ?? toolName, ["input_schema"] = JsonNode.Parse(toolSchema) });

                    payload["tool_choice"] = new JsonObject { ["type"] = "auto" };
                }
                var body = payload.ToJsonString();
                log.Request = Cut(body, 20000);
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = http.Send(request);
                var answer = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                log.Response = Cut(answer, 20000);
                if (!response.IsSuccessStatusCode)
                    throw new BusinessException($"{provider} answered {(int)response.StatusCode}: {Cut(answer, 300)}");

                using var doc = JsonDocument.Parse(answer);
                var root = doc.RootElement;
                var texts = new List<string>();
                if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                    foreach (var block in content.EnumerateArray())
                    {
                        var type = block.TryGetProperty("type", out var t) ? t.GetString() : "";
                        if (type == "text" && block.TryGetProperty("text", out var tx)) texts.Add(tx.GetString());
                        if (type == "tool_use" && block.TryGetProperty("input", out var input)) result.Json = input.GetRawText();
                    }
                result.Text = string.Join("\n", texts).Trim();
                if (!string.IsNullOrWhiteSpace(toolSchema) && string.IsNullOrWhiteSpace(result.Json) && result.Text != "")
                    result.Json = AiGatewayClient.ExtractJsonObject(result.Text);
                if (root.TryGetProperty("usage", out var usage))
                {
                    if (usage.TryGetProperty("input_tokens", out var it) && it.ValueKind == JsonValueKind.Number) log.InputTokens = it.GetInt64();
                    if (usage.TryGetProperty("output_tokens", out var ot) && ot.ValueKind == JsonValueKind.Number) log.OutputTokens = ot.GetInt64();
                }
            }
            if (!string.IsNullOrWhiteSpace(toolSchema) && string.IsNullOrWhiteSpace(result.Json))
                throw new BusinessException("The model gave no structured answer.");
            result.Ok = true;
            log.Status = "OK";
            return result;
        }
        catch (AiGatewayException ex)
        {

            result.Ok = false;
            result.Error = ex.Kind + ": " + ex.Message;
            log.Status = "ERROR";
            log.Error = Cut(result.Error, 2000);
            if (log.Request == "" && !string.IsNullOrEmpty(ex.RequestJson)) log.Request = Cut(ex.RequestJson, 20000);
            if (log.Response == "" && !string.IsNullOrEmpty(ex.ResponseBody)) log.Response = Cut(ex.ResponseBody, 20000);
            App.Log.Warning($"[AI] {code} failed ({ex.Kind}): {ex.Message}");
            return result;
        }
        catch (Exception ex)
        {
            result.Ok = false;
            result.Error = ex.Message;
            log.Status = "ERROR";
            log.Error = Cut(ex.Message, 2000);
            App.Log.Warning($"[AI] {code} failed: {ex.Message}");
            return result;
        }
        finally
        {
            log.DurationMs = watch.ElapsedMilliseconds;
            App.Log.Info($"[AI] {code} via {provider} {model.ModelName} -> {log.Status} in {log.DurationMs} ms (tokens {log.InputTokens}/{log.OutputTokens}).");
        }
    }

    public static string RefusedLocally(string endpoint)
    {
        if (Environment.GetEnvironmentVariable("JV_TEST") != "true") return null;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) return "the endpoint is not an absolute URL";
        var host = uri.Host.ToLowerInvariant();
        if (host == "localhost" || host == "127.0.0.1" || host == "::1" || host == "[::1]") return null;
        return $"refused on a test instance (JV_TEST): {uri.Host} is not a local stub - no AI provider is called with local data";
    }

    private static string ExtractJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return "";
        var candidate = text.Substring(start, end - start + 1);
        try { using var _ = JsonDocument.Parse(candidate); return candidate; } catch { return ""; }
    }

    public static string KeyOf(AiModel model) => Secrets.Resolve((model?.ApiKey ?? "").Trim());

    public static string Cut(string s, int max) => string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s.Substring(0, max) + "...");

    public static string AnswerJson(AiCallLog log)
    {
        if (log == null || string.IsNullOrWhiteSpace(log.Response)) return "";
        try
        {
            var parsed = AiGatewayClient.ParseResponse(log.Response);
            if (parsed.HasChoices) return parsed.ToolArguments.Length > 0 ? parsed.ToolArguments : AiGatewayClient.ExtractJsonObject(parsed.Text);
            using var doc = JsonDocument.Parse(log.Response);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                foreach (var block in content.EnumerateArray())
                {
                    var type = block.TryGetProperty("type", out var t) ? t.GetString() : "";
                    if (type == "tool_use" && block.TryGetProperty("input", out var input)) return input.GetRawText();
                }
            return AnswerTextOf(root) is var text && text != "" ? AiGatewayClient.ExtractJsonObject(text) : "";
        }
        catch (JsonException) { return ""; }
    }

    public static string AnswerText(AiCallLog log)
    {
        if (log == null || string.IsNullOrWhiteSpace(log.Response)) return "";
        try
        {
            var parsed = AiGatewayClient.ParseResponse(log.Response);
            if (parsed.HasChoices) return parsed.Text.Trim();
            using var doc = JsonDocument.Parse(log.Response);
            return AnswerTextOf(doc.RootElement);
        }
        catch (JsonException) { return ""; }
    }

    private static string AnswerTextOf(JsonElement root)
    {
        var texts = new List<string>();
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            foreach (var block in content.EnumerateArray())
                if ((block.TryGetProperty("type", out var t) ? t.GetString() : "") == "text" && block.TryGetProperty("text", out var tx)) texts.Add(tx.GetString());
        return string.Join("\n", texts).Trim();
    }
}

public static class GeminiFiles
{

    public const int InlineLimitBytes = 14 * 1024 * 1024;

    public static string Upload(string baseUrl, string key, byte[] bytes, string mime, string name, TimeSpan timeout)
    {

        var root = new Uri(baseUrl);
        var uploadStart = root.GetLeftPart(UriPartial.Authority) + "/upload" + root.AbsolutePath.TrimEnd('/') + "/files";
        using var http = new HttpClient { Timeout = timeout < TimeSpan.FromMinutes(10) ? TimeSpan.FromMinutes(10) : timeout };

        using var start = new HttpRequestMessage(HttpMethod.Post, uploadStart);
        start.Headers.Add("x-goog-api-key", key);
        start.Headers.Add("X-Goog-Upload-Protocol", "resumable");
        start.Headers.Add("X-Goog-Upload-Command", "start");
        start.Headers.Add("X-Goog-Upload-Header-Content-Length", bytes.Length.ToString());
        start.Headers.Add("X-Goog-Upload-Header-Content-Type", mime);
        start.Content = new StringContent(new JsonObject { ["file"] = new JsonObject { ["display_name"] = name ?? "audio" } }.ToJsonString(), Encoding.UTF8, "application/json");
        using var started = http.Send(start);
        var startBody = started.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!started.IsSuccessStatusCode || !started.Headers.TryGetValues("X-Goog-Upload-URL", out var urls))
            throw new BusinessException($"GEMINI upload refused ({(int)started.StatusCode}): {AiService.Cut(startBody, 300)}");
        var uploadUrl = urls.First();

        using var send = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
        send.Headers.Add("X-Goog-Upload-Offset", "0");
        send.Headers.Add("X-Goog-Upload-Command", "upload, finalize");
        send.Content = new ByteArrayContent(bytes);
        using var sent = http.Send(send);
        var sentBody = sent.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!sent.IsSuccessStatusCode) throw new BusinessException($"GEMINI upload failed ({(int)sent.StatusCode}): {AiService.Cut(sentBody, 300)}");
        using var doc = JsonDocument.Parse(sentBody);
        var file = doc.RootElement.GetProperty("file");
        var uri = file.GetProperty("uri").GetString();
        var fileName = file.TryGetProperty("name", out var n) ? n.GetString() : null;
        var state = file.TryGetProperty("state", out var st) ? st.GetString() : "ACTIVE";

        var waited = 0;
        while (state == "PROCESSING" && fileName != null && waited < 300)
        {
            System.Threading.Thread.Sleep(5000); waited += 5;
            using var get = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/" + fileName);
            get.Headers.Add("x-goog-api-key", key);
            using var got = http.Send(get);
            var gotBody = got.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!got.IsSuccessStatusCode) break;
            using var g = JsonDocument.Parse(gotBody);
            state = g.RootElement.TryGetProperty("state", out var s2) ? s2.GetString() : "ACTIVE";
        }
        if (state == "FAILED") throw new BusinessException("GEMINI could not process the uploaded recording.");
        App.Log.Info($"[AI] Gemini file {fileName}: {bytes.Length} B, {state}, waited {waited} s");
        return uri;
    }
}
