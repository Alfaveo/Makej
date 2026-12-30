namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public static class AiGatewayClient
{

    public static string NormalizeBaseUrl(string endpoint)
    {
        var url = (endpoint ?? "").Trim().TrimEnd('/');
        if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - "/chat/completions".Length);
        if (url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - 3);
        return url.TrimEnd('/');
    }

    public static (string Prefix, string Bare) SplitModel(string routed)
    {
        if (string.IsNullOrWhiteSpace(routed)) return (null, null);
        var r = routed.Trim();
        var slash = r.IndexOf('/');
        return slash <= 0 ? (null, r) : (r.Substring(0, slash).Trim().ToLowerInvariant(), r.Substring(slash + 1).Trim());
    }

    public sealed class ChatRequest
    {
        public string BaseUrl;
        public string ApiKey;
        public string Model;
        public string SystemPrompt;
        public string UserText = "";
        public int MaxTokens;
        public double? Temperature;
        public string ReasoningEffort;
        public string[] Tags;

        public string ToolName;
        public string ToolDescription;
        public string ToolSchema;
        public bool ThrowOnTruncation = true;
        public int MinUsableChars;
        public bool LowEffortOnRetry;
        public TimeSpan? Timeout;

        public byte[] Audio;
        public string AudioFormat;
    }

    static Dictionary<string, object> AudioPart(ChatRequest req)
    {
        var f = string.IsNullOrWhiteSpace(req.AudioFormat) ? "mp3" : req.AudioFormat.Trim();
        if (f.Contains("/"))
            return new Dictionary<string, object> { ["type"] = "file", ["file"] = new Dictionary<string, object> { ["file_data"] = "data:" + f + ";base64," + Convert.ToBase64String(req.Audio) } };
        return new Dictionary<string, object> { ["type"] = "input_audio", ["input_audio"] = new Dictionary<string, object> { ["data"] = Convert.ToBase64String(req.Audio), ["format"] = f } };
    }

    public sealed class ChatResult
    {
        public string Text = "";
        public string Refusal = "";

        public string ToolArguments = "";
        public string FinishReason;
        public string Model;
        public int? InputTokens;
        public int? OutputTokens;
        public int? ReasoningTokens;
        public decimal? Cost;
        public string GatewayCallId;
        public long HttpMs;
        public int Attempts = 1;
        public string EffectiveEffort;

        public string RequestJson = "";
        public string ResponseBody = "";
    }

    public static bool IsRefusal(ChatResult r) =>
        r != null && (ClassifyFinish(r.FinishReason, r.Text) == FinishOutcome.Refused || (r.Text.Length == 0 && r.ToolArguments.Length == 0 && r.Refusal.Length > 0));

    internal const int DefaultMaxTokens = 16000;
    internal const int MaxTokensCeiling = 128000;
    internal const int MinTokens = 16;

    internal static readonly TimeSpan ChatTimeout = TimeSpan.FromSeconds(120);

    private static readonly HttpClient Http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    private static readonly TimeSpan[] RetryDelays = { TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30) };

    private const long LongFailureMs = 60_000;

    internal static bool IsTransient(AiGatewayErrorKind kind) =>
        kind == AiGatewayErrorKind.Network || kind == AiGatewayErrorKind.Timeout || kind == AiGatewayErrorKind.Server
        || kind == AiGatewayErrorKind.RateLimit || kind == AiGatewayErrorKind.EmptyResponse;

    private static bool IsSuccess(HttpStatusCode status) => (int)status >= 200 && (int)status < 300;

    private sealed class RawResponse
    {
        public HttpStatusCode Status;
        public string Body = "";
        public long ElapsedMs;
        public decimal? Cost;
        public string CallId;
        public double? RetryAfterSeconds;
    }

    private static async Task<RawResponse> SendAsync(HttpRequestMessage request, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var sw = Stopwatch.StartNew();
        try
        {
            using var response = await Http.SendAsync(request, cts.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            sw.Stop();
            return new RawResponse
            {
                Status = response.StatusCode,
                Body = body ?? "",
                ElapsedMs = sw.ElapsedMilliseconds,
                Cost = ParseCost(Header(response, "x-litellm-response-cost")),
                CallId = Header(response, "x-litellm-call-id"),
                RetryAfterSeconds = ParseRetryAfter(Header(response, "retry-after")),
            };
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            var message = $"AI gateway request timed out after {timeout.TotalSeconds:0} s ({request.RequestUri}).";
            App.Log.Error(message);
            throw new AiGatewayException(message, ex) { Kind = AiGatewayErrorKind.Timeout, ElapsedMs = sw.ElapsedMilliseconds };
        }
        catch (HttpRequestException ex)
        {
            var message = $"AI gateway HTTP request failed (network/DNS/TLS) at {request.RequestUri}: {ex.Message}";
            App.Log.Error(message);
            throw new AiGatewayException(message, ex) { Kind = AiGatewayErrorKind.Network, ElapsedMs = sw.ElapsedMilliseconds };
        }
    }

    private static string Header(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values)) return values.FirstOrDefault();
        if (response.Content != null && response.Content.Headers.TryGetValues(name, out var contentValues)) return contentValues.FirstOrDefault();
        return null;
    }

    internal static decimal? ParseCost(string header)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;
        if (!decimal.TryParse(header.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var cost)) return null;
        return cost > 0 ? cost : (decimal?)null;
    }

    private static double? ParseRetryAfter(string header)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;
        return double.TryParse(header.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : (double?)null;
    }

    public static ChatResult Chat(ChatRequest req) => ChatAsync(req).GetAwaiter().GetResult();

    public static async Task<ChatResult> ChatAsync(ChatRequest req, CancellationToken ct = default)
    {
        if (req == null) throw new ArgumentNullException(nameof(req));
        if (string.IsNullOrWhiteSpace(req.Model)) throw new AiGatewayException("The gateway model is empty (AiModel.ModelName).") { Kind = AiGatewayErrorKind.ModelNotFound };
        var baseUrl = NormalizeBaseUrl(req.BaseUrl);
        if (baseUrl.Length == 0) throw new AiGatewayException("AI gateway endpoint is empty (AiModel.Endpoint).") { Kind = AiGatewayErrorKind.Auth };
        var key = (req.ApiKey ?? "").Trim();
        if (key.Length == 0) throw new AiGatewayException("AI gateway API key is empty (AiModel.ApiKey).") { Kind = AiGatewayErrorKind.Auth };

        var prefix = SplitModel(req.Model).Prefix;
        var maxTokens = ClampMaxTokens(req.MaxTokens, req.Model);
        var temperature = EffectiveTemperature(prefix, req.Temperature, req.Model);
        var effort = req.ReasoningEffort;
        var sendStore = prefix == "openai";
        var loweredOnce = false;
        var longFailures = 0;
        var lastRequest = "";
        var lastResponse = "";

        for (var attempt = 1; ; attempt++)
        {
            var attemptEffort = req.LowEffortOnRetry && attempt > 1 ? "low" : effort;
            try
            {
                var result = await OnceAsync(baseUrl, key, req, maxTokens, attemptEffort, temperature, sendStore, ct, s => lastRequest = s, s => lastResponse = s).ConfigureAwait(false);
                result.Attempts = attempt;
                return result;
            }
            catch (AiGatewayException ex) when (ex.Kind == AiGatewayErrorKind.UnsupportedParameter)
            {
                var which = DroppableParameter(ex);
                if (which == "temperature" && temperature.HasValue) { App.Log.Warning($"AiGateway: {req.Model} rejected 'temperature' - resending without it."); temperature = null; continue; }
                if (which == "store" && sendStore) { App.Log.Warning($"AiGateway: {req.Model} rejected 'store' - resending without it."); sendStore = false; continue; }
                if (which == "reasoning" && effort != null) { App.Log.Warning($"AiGateway: {req.Model} rejected reasoning_effort='{effort}' - resending with the model default."); effort = null; continue; }
                if (which == "tools" && req.ToolName != null)
                {

                    App.Log.Warning($"AiGateway: {req.Model} rejected tools - resending as response_format json_object.");
                    req = CloneWithoutTools(req);
                    continue;
                }
                ex.RequestJson = lastRequest; ex.ResponseBody = lastResponse;
                throw;
            }
            catch (AiGatewayException ex) when (ex.Kind == AiGatewayErrorKind.Truncated && req.ThrowOnTruncation && !loweredOnce && CanLowerEffort(attemptEffort))
            {
                App.Log.Warning($"AiGateway: answer cut off at max_tokens={maxTokens} with reasoning_effort={attemptEffort ?? "default"} - retrying once with reasoning_effort=low (model={req.Model}).");
                effort = "low";
                loweredOnce = true;
            }
            catch (AiGatewayException ex) when (attempt <= RetryDelays.Length && IsTransient(ex.Kind))
            {
                if ((ex.Kind == AiGatewayErrorKind.Server || ex.Kind == AiGatewayErrorKind.Timeout) && ex.ElapsedMs > LongFailureMs && ++longFailures > 1)
                { ex.RequestJson = lastRequest; ex.ResponseBody = lastResponse; throw; }
                var delay = RetryDelays[attempt - 1];
                if (ex.RetryAfterSeconds.HasValue && ex.RetryAfterSeconds.Value > delay.TotalSeconds) delay = TimeSpan.FromSeconds(Math.Min(ex.RetryAfterSeconds.Value, 60));
                App.Log.Warning($"AiGateway attempt {attempt}/{RetryDelays.Length + 1} failed ({ex.Kind}, model={req.Model}); retrying in {delay.TotalSeconds:0}s.");
                await System.Threading.Tasks.Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (AiGatewayException ex)
            {
                ex.RequestJson = lastRequest; ex.ResponseBody = lastResponse;
                throw;
            }
        }
    }

    private static ChatRequest CloneWithoutTools(ChatRequest r) => new ChatRequest
    {
        BaseUrl = r.BaseUrl,
        ApiKey = r.ApiKey,
        Model = r.Model,
        SystemPrompt = r.SystemPrompt + "\n\nAnswer with one JSON object that follows this schema:\n" + r.ToolSchema,
        UserText = r.UserText,
        MaxTokens = r.MaxTokens,
        Temperature = r.Temperature,
        ReasoningEffort = r.ReasoningEffort,
        Tags = r.Tags,
        ToolName = null,
        ToolDescription = null,
        ToolSchema = r.ToolSchema,
        ThrowOnTruncation = r.ThrowOnTruncation,
        MinUsableChars = r.MinUsableChars,
        LowEffortOnRetry = r.LowEffortOnRetry,
        Timeout = r.Timeout,
    };

    private static readonly JsonSerializerOptions PayloadJson = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string SerializePayload(Dictionary<string, object> payload) => JsonSerializer.Serialize(payload, PayloadJson);

    private static async Task<ChatResult> OnceAsync(string baseUrl, string key, ChatRequest req, int maxTokens, string effort, double? temperature, bool sendStore,
        CancellationToken ct, Action<string> requestSink, Action<string> responseSink)
    {
        var json = SerializePayload(BuildPayload(req, maxTokens, effort, temperature, sendStore));
        requestSink(json);
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/v1/chat/completions") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var tags = TagHeader(req.Tags);
        if (tags != null) request.Headers.TryAddWithoutValidation("x-litellm-tags", tags);

        var raw = await SendAsync(request, req.Timeout ?? ChatTimeout, ct).ConfigureAwait(false);
        responseSink(raw.Body);
        if (!IsSuccess(raw.Status)) throw ErrorFrom(raw, "chat", req.Model);

        ParsedChat r;
        try { r = ParseResponse(raw.Body); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            var message = $"AI gateway response JSON has an unexpected shape (model={req.Model}); body={Snippet(raw.Body)}; error={ex.Message}";
            App.Log.Error(message);
            throw new AiGatewayException(message, ex) { Kind = AiGatewayErrorKind.Parse, StatusCode = raw.Status, Model = req.Model, ResponseBodySnippet = Snippet(raw.Body) };
        }
        if (r.Error != null && !r.HasChoices) throw ErrorFrom(raw, "chat", req.Model, r.Error);

        var result = new ChatResult
        {
            Text = r.Text,
            Refusal = r.Refusal,
            ToolArguments = r.ToolArguments,
            FinishReason = r.FinishReason,
            Model = req.Model,
            InputTokens = r.InputTokens,
            OutputTokens = r.OutputTokens,
            ReasoningTokens = r.ReasoningTokens,
            Cost = raw.Cost,
            GatewayCallId = raw.CallId,
            HttpMs = raw.ElapsedMs,
            EffectiveEffort = effort,
            RequestJson = json,
            ResponseBody = raw.Body,
        };
        App.Log.Debug($"[AI] gateway model={req.Model} finish={r.FinishReason ?? "n/a"} in={Fmt(r.InputTokens)} out={Fmt(r.OutputTokens)} reasoning={Fmt(r.ReasoningTokens)} "
            + $"cost={(raw.Cost.HasValue ? raw.Cost.Value.ToString(CultureInfo.InvariantCulture) : "n/a")} chars={r.Text.Length} tool={(r.ToolArguments.Length > 0 ? "yes" : "no")} effort={effort ?? "default"} httpMs={raw.ElapsedMs} callId={raw.CallId ?? "n/a"}");

        if (!r.HasChoices)
            throw new AiGatewayException($"AI gateway returned no choices (model={req.Model}); body={Snippet(raw.Body)}") { Kind = AiGatewayErrorKind.EmptyResponse, StatusCode = raw.Status, Model = req.Model, ResponseBodySnippet = Snippet(raw.Body) };

        if (r.ToolArguments.Length > 0 && ClassifyFinish(r.FinishReason, r.Text) != FinishOutcome.Truncated) return result;

        switch (ClassifyFinish(r.FinishReason, r.Text))
        {
            case FinishOutcome.Completed:
                if (req.MinUsableChars > 0 && r.Text.Trim().Length < req.MinUsableChars && r.ToolArguments.Length == 0)
                    throw new AiGatewayException($"The model returned an unusable answer (finish_reason={r.FinishReason ?? "n/a"}, chars={r.Text.Length}, model={req.Model}).") { Kind = AiGatewayErrorKind.EmptyResponse, StatusCode = raw.Status, Model = req.Model };
                return result;
            case FinishOutcome.Truncated:
                if (!req.ThrowOnTruncation) return result;
                throw new AiGatewayException($"The model stopped at the output ceiling (max_tokens={maxTokens}, output={Fmt(r.OutputTokens)}, reasoning={Fmt(r.ReasoningTokens)}, chars={r.Text.Length}, model={req.Model}). The answer is cut off, so it is not a result - raise the AI model's Max tokens or shorten the input.")
                { Kind = AiGatewayErrorKind.Truncated, StatusCode = raw.Status, Model = req.Model };
            case FinishOutcome.Refused:
                App.Log.Warning($"AiGateway: the model refused (finish_reason={r.FinishReason ?? "n/a"}, model={req.Model}); body={Snippet(raw.Body, 600)}");
                return result;
            default:
                throw new AiGatewayException($"The model returned no answer (finish_reason={r.FinishReason ?? "n/a"}, model={req.Model}).") { Kind = AiGatewayErrorKind.EmptyResponse, StatusCode = raw.Status, Model = req.Model, ResponseBodySnippet = Snippet(raw.Body) };
        }
    }

    internal static Dictionary<string, object> BuildPayload(ChatRequest req, int maxTokens, string effort, double? temperature, bool sendStore)
    {
        var messages = new List<object>();
        if (!string.IsNullOrEmpty(req.SystemPrompt)) messages.Add(new Dictionary<string, object> { ["role"] = "system", ["content"] = req.SystemPrompt });

        var text = string.IsNullOrWhiteSpace(req.UserText) ? "(no input)" : req.UserText;
        if (req.Audio != null && req.Audio.Length > 0)
            messages.Add(new Dictionary<string, object>
            {
                ["role"] = "user",
                ["content"] = new List<object>
                {
                    new Dictionary<string, object> { ["type"] = "text", ["text"] = text },
                    AudioPart(req),
                },
            });
        else messages.Add(new Dictionary<string, object> { ["role"] = "user", ["content"] = text });
        var payload = new Dictionary<string, object>
        {
            ["model"] = req.Model,
            ["messages"] = messages,
            ["max_tokens"] = maxTokens,
            ["stream"] = false,

            ["drop_params"] = true,
        };
        if (temperature.HasValue) payload["temperature"] = temperature.Value;
        if (!string.IsNullOrWhiteSpace(effort)) payload["reasoning_effort"] = effort;
        if (sendStore) payload["store"] = false;
        if (!string.IsNullOrWhiteSpace(req.ToolName) && !string.IsNullOrWhiteSpace(req.ToolSchema))
        {
            payload["tools"] = new List<object>
            {
                new Dictionary<string, object>
                {
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object> { ["name"] = req.ToolName, ["description"] = req.ToolDescription ?? req.ToolName, ["parameters"] = JsonDocument.Parse(req.ToolSchema).RootElement.Clone() },
                },
            };
            payload["tool_choice"] = new Dictionary<string, object> { ["type"] = "function", ["function"] = new Dictionary<string, object> { ["name"] = req.ToolName } };
        }
        else if (!string.IsNullOrWhiteSpace(req.ToolSchema))
            payload["response_format"] = new Dictionary<string, object> { ["type"] = "json_object" };
        return payload;
    }

    internal static int ClampMaxTokens(int maxTokens, string model)
    {
        if (maxTokens <= 0) return DefaultMaxTokens;
        if (maxTokens > MaxTokensCeiling) { App.Log.Warning($"AiGateway: MaxTokens {maxTokens} is above the ceiling of {MaxTokensCeiling}, using the ceiling (model={model})."); return MaxTokensCeiling; }
        if (maxTokens < MinTokens) { App.Log.Warning($"AiGateway: MaxTokens {maxTokens} is below the minimum of {MinTokens}, using the minimum (model={model})."); return MinTokens; }
        return maxTokens;
    }

    internal static double? EffectiveTemperature(string prefix, double? temperature, string model)
    {
        if (prefix == "gemini") return temperature ?? 0.2;
        if (prefix == "anthropic" && temperature.HasValue && temperature.Value > 1)
        {
            App.Log.Warning($"AiGateway: temperature {temperature.Value.ToString(CultureInfo.InvariantCulture)} is above Anthropic's ceiling of 1, using 1 (model={model}).");
            return 1;
        }
        return temperature;
    }

    internal static bool CanLowerEffort(string effort) => effort == null || effort == "medium" || effort == "high" || effort == "xhigh" || effort == "max";

    public static string[] Tags(string source, string routedModel, string tenantCode = null)
    {
        var tags = new List<string> { "app:makej" };
        var prefix = SplitModel(routedModel).Prefix;
        if (prefix != null) tags.Add("provider:" + prefix);
        if (!string.IsNullOrWhiteSpace(source)) tags.Add("source:" + SanitizeTag(source));
        if (!string.IsNullOrWhiteSpace(tenantCode)) tags.Add("tenant:" + SanitizeTag(tenantCode));
        return tags.ToArray();
    }

    private static string TagHeader(string[] tags) => tags == null || tags.Length == 0 ? null : string.Join(",", tags.Where(t => !string.IsNullOrWhiteSpace(t)));

    internal static string SanitizeTag(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.' || c == ':' || c == '/';
            sb.Append(ok ? c : '-');
        }
        var s = Regex.Replace(sb.ToString(), "-{2,}", "-").Trim('-');
        return s.Length <= 60 ? s : s.Substring(0, 60);
    }

    internal sealed class ParsedChat
    {
        public bool HasChoices;
        public string Text = "";
        public string Refusal = "";
        public string ToolArguments = "";
        public string FinishReason;
        public int? InputTokens;
        public int? OutputTokens;
        public int? ReasoningTokens;
        public ParsedError Error;
    }

    internal static ParsedChat ParseResponse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var r = new ParsedChat();
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object) r.Error = ErrorFromElement(err);
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            r.HasChoices = true;
            var choice = choices[0];
            r.FinishReason = GetString(choice, "finish_reason");
            if (choice.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
            {
                if (message.TryGetProperty("content", out var content))
                {
                    if (content.ValueKind == JsonValueKind.String) r.Text = content.GetString() ?? "";
                    else if (content.ValueKind == JsonValueKind.Array)
                    {
                        var sb = new StringBuilder();
                        foreach (var part in content.EnumerateArray()) if (GetString(part, "type") == "text") sb.Append(GetString(part, "text"));
                        r.Text = sb.ToString();
                    }
                }
                r.Refusal = GetString(message, "refusal") ?? "";
                if (message.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array && calls.GetArrayLength() > 0)
                {
                    var call = calls[0];
                    if (call.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object && fn.TryGetProperty("arguments", out var args))
                        r.ToolArguments = args.ValueKind == JsonValueKind.String ? (args.GetString() ?? "") : args.GetRawText();
                }
            }
        }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            r.InputTokens = GetInt(usage, "prompt_tokens");
            r.OutputTokens = GetInt(usage, "completion_tokens");
            if (usage.TryGetProperty("completion_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object) r.ReasoningTokens = GetInt(details, "reasoning_tokens");
        }
        return r;
    }

    public static string ExtractJsonObject(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = text.Trim();

        var fence = Regex.Match(t, "```(?:json)?\\s*([\\s\\S]*?)```");
        if (fence.Success) t = fence.Groups[1].Value.Trim();
        var start = t.IndexOf('{');
        var end = t.LastIndexOf('}');
        if (start < 0 || end <= start) return "";
        var candidate = t.Substring(start, end - start + 1);
        try { using var _ = JsonDocument.Parse(candidate); return candidate; } catch { return ""; }
    }

    internal enum FinishOutcome { Completed, Truncated, Refused, Empty }

    internal static FinishOutcome ClassifyFinish(string finishReason, string text)
    {
        var f = (finishReason ?? "").Trim().ToLowerInvariant();
        switch (f)
        {
            case "":
            case "stop":
            case "end_turn":
            case "stop_sequence":
            case "tool_calls":
            case "tool_use":
            case "function_call":
                return FinishOutcome.Completed;
            case "length":
            case "max_tokens":
            case "max_output_tokens":
                return FinishOutcome.Truncated;
            case "content_filter":
            case "refusal":
            case "safety":
            case "recitation":
            case "prohibited_content":
            case "blocklist":
            case "spii":
                return FinishOutcome.Refused;
        }
        if (string.IsNullOrEmpty(text)) return FinishOutcome.Empty;
        App.Log.Warning($"AiGateway: unknown finish_reason '{finishReason}' with {text.Length} chars of text - accepted.");
        return FinishOutcome.Completed;
    }

    internal sealed class ParsedError { public string Type; public string Code; public string Message; public string Param; }

    internal static ParsedError TryParseError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object) return ErrorFromElement(err);
                if (err.ValueKind == JsonValueKind.String) return new ParsedError { Message = err.GetString() };
            }
            if (root.TryGetProperty("detail", out var detail)) return new ParsedError { Message = detail.ValueKind == JsonValueKind.String ? detail.GetString() : detail.GetRawText() };
            return null;
        }
        catch (JsonException) { return null; }
    }

    private static ParsedError ErrorFromElement(JsonElement err) => new ParsedError
    {
        Type = GetString(err, "type"),
        Code = err.TryGetProperty("code", out var code) ? (code.ValueKind == JsonValueKind.String ? code.GetString() : code.ValueKind == JsonValueKind.Number ? code.GetRawText() : null) : null,
        Message = GetString(err, "message"),
        Param = GetString(err, "param"),
    };

    internal static AiGatewayErrorKind ClassifyError(HttpStatusCode status, ParsedError err)
    {
        var s = (int)status;
        var text = ((err?.Message ?? "") + " " + (err?.Type ?? "") + " " + (err?.Code ?? "")).ToLowerInvariant();
        if (Any(text, "insufficient_quota", "credit balance", "credit_balance", "billing", "spend_limit_exceeded", "usage_limit_exceeded", "budget has been exceeded", "exceededbudget", "budget_exceeded", "exceeded your current quota", "payment required") || s == 402)
            return AiGatewayErrorKind.Quota;
        if (s == 401 || Any(text, "token_not_found_in_db", "invalid proxy server token", "invalid_api_key", "incorrect api key", "authenticationerror", "authentication error", "invalid x-api-key", "api key not valid"))
            return AiGatewayErrorKind.Auth;
        if (s == 403 || Any(text, "team_model_access_denied", "team not allowed to access model", "key not allowed to access model", "permission_denied", "permissiondeniederror"))
            return AiGatewayErrorKind.Permission;
        if (s == 404 || Any(text, "notfounderror", "model_not_found", "no healthy deployments", "invalid model name", "not a valid model", "llm provider not provided", "is not found"))
            return AiGatewayErrorKind.ModelNotFound;
        if (s == 429 || Any(text, "ratelimiterror", "rate_limit", "rate limit", "slow_down", "resource_exhausted"))
            return AiGatewayErrorKind.RateLimit;
        if (s == 413 || Any(text, "context_length_exceeded", "contextwindowexceeded", "maximum context length", "prompt is too long", "request entity too large", "request_too_large"))
            return AiGatewayErrorKind.RequestTooLarge;
        if (Any(text, "contentpolicyviolation", "content_policy", "content policy"))
            return AiGatewayErrorKind.ContentFiltered;
        if (Any(text, "unsupportedparamserror", "unsupported_parameter", "unsupported_value", "unsupported parameter", "unsupported value", "does not support parameters", "does not support temperature", "doesn't support temperature", "does not support tools", "tool use is not supported", "function calling is not supported"))
            return AiGatewayErrorKind.UnsupportedParameter;
        if (s == 408 || s == 524 || Any(text, "timeout error", "apitimeouterror"))
            return AiGatewayErrorKind.Timeout;
        if (s >= 500 || Any(text, "internalservererror", "serviceunavailable", "server_error", "overloaded", "badgateway", "gatewaytimeout", "apiconnectionerror"))
            return AiGatewayErrorKind.Server;
        if (s == 400) return AiGatewayErrorKind.BadRequest;
        return AiGatewayErrorKind.Http;
    }

    private static bool Any(string haystack, params string[] needles) => needles.Any(n => haystack.IndexOf(n, StringComparison.Ordinal) >= 0);

    internal static string DroppableParameter(AiGatewayException ex)
    {
        var param = (ex?.ErrorParam ?? "").Trim().ToLowerInvariant();
        if (param.StartsWith("temperature", StringComparison.Ordinal)) return "temperature";
        if (param.StartsWith("store", StringComparison.Ordinal)) return "store";
        if (param.StartsWith("reasoning", StringComparison.Ordinal) || param.StartsWith("thinking", StringComparison.Ordinal)) return "reasoning";
        if (param.StartsWith("tool", StringComparison.Ordinal) || param.StartsWith("function", StringComparison.Ordinal)) return "tools";
        var text = (ex?.Message ?? "").ToLowerInvariant();
        if (text.Contains("temperature")) return "temperature";
        if (text.Contains("'store'") || text.Contains("\"store\"")) return "store";
        if (text.Contains("reasoning") || text.Contains("thinking")) return "reasoning";
        if (text.Contains("tool") || text.Contains("function calling")) return "tools";
        return null;
    }

    private static AiGatewayException ErrorFrom(RawResponse raw, string what, string model, ParsedError parsed = null)
    {
        var err = parsed ?? TryParseError(raw.Body);
        var kind = ClassifyError(raw.Status, err);
        var message = $"AI gateway error ({what}): {(int)raw.Status} {raw.Status}; type={err?.Type ?? "n/a"}; code={err?.Code ?? "n/a"}; param={err?.Param ?? "n/a"}; model={model ?? "n/a"}; message={Snippet(err?.Message ?? raw.Body, 1500)}";
        App.Log.Error(message);
        return new AiGatewayException(message)
        {
            Kind = kind,
            StatusCode = raw.Status,
            Model = model,
            ErrorType = err?.Type,
            ErrorCode = err?.Code,
            ErrorParam = err?.Param,
            ResponseBodySnippet = Snippet(raw.Body),
            ElapsedMs = raw.ElapsedMs,
            RetryAfterSeconds = raw.RetryAfterSeconds,
        };
    }

    private static string GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? GetInt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : (int?)null;

    private static string Fmt(int? n) => n.HasValue ? n.Value.ToString(CultureInfo.InvariantCulture) : "n/a";

    internal static string Snippet(string text, int maxChars = 2000)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= maxChars ? text : text.Substring(0, maxChars) + "...(truncated)";
    }
}

public enum AiGatewayErrorKind
{
    Unknown = 0,

    Auth,

    Permission,

    Quota,

    RateLimit,

    ModelNotFound,

    RequestTooLarge,

    UnsupportedParameter,

    BadRequest,

    ContentFiltered,

    Server,

    Timeout,

    Network,

    Http,

    Parse,

    EmptyResponse,

    Truncated,
}

public sealed class AiGatewayException : Exception
{
    public AiGatewayException(string message) : base(message) { }
    public AiGatewayException(string message, Exception innerException) : base(message, innerException) { }

    public AiGatewayErrorKind Kind { get; init; } = AiGatewayErrorKind.Unknown;
    public HttpStatusCode? StatusCode { get; init; }
    public string Model { get; init; }
    public string ErrorType { get; init; }
    public string ErrorCode { get; init; }
    public string ErrorParam { get; init; }
    public string ResponseBodySnippet { get; init; }
    public long ElapsedMs { get; init; }
    public double? RetryAfterSeconds { get; init; }

    public string RequestJson { get; set; } = "";
    public string ResponseBody { get; set; } = "";
}
