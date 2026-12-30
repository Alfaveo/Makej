namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public static class MeetingAudio
{
    public const string Transcript = "TRANSCRIPT";
    public const double PartSeconds = 30 * 60;
    public const int PartBytes = 20 * 1024 * 1024;

    public const int GeminiMaxBytes = 300 * 1024 * 1024;
    [ThreadStatic] static int partBytes;

    [ThreadStatic] static bool english;

    public const double CoverageToleranceSeconds = 120;
    public const double CoverageToleranceRatio = 0.1;
    public const double OvershootToleranceSeconds = 30;

    public const string ThinkingLevel = "low";
    public const string IncompleteMark = "[INCOMPLETE TRANSCRIPT]";
    public const string IncompleteMarkEn = "[INCOMPLETE TRANSCRIPT]";
    static string T(string en, string cs) => en;

    static readonly Dictionary<string, string> MimeByExtension = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = "audio/mp3", [".mpeg"] = "audio/mpeg", [".mpga"] = "audio/mpeg", [".wav"] = "audio/wav", [".wave"] = "audio/wav",
        [".aiff"] = "audio/aiff", [".aif"] = "audio/aiff", [".aac"] = "audio/aac", [".flac"] = "audio/flac", [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg", [".opus"] = "audio/ogg", [".m4a"] = "audio/mp4", [".mp4"] = "video/mp4", [".m4v"] = "video/mp4",
        [".mov"] = "video/quicktime", [".webm"] = "video/webm",
    };

    public const string TimestampContract = "\n\nStart each turn with elapsed time [mm:ss] or [h:mm:ss] and the speaker followed by a colon. Use consistent names if known or Speaker 1, Speaker 2, etc. Omit filler sounds and transcribe everything else verbatim.";

    public const string TimestampContractEn = "\n\nTIMES: start every paragraph (turn) of the transcript with the time in square brackets [mm:ss] (after the first hour [h:mm:ss]) from the start of this recording, then the speaker's name and a colon, e.g. \"[12:05] John Smith: …\". Take the speakers' names from the participants; when you do not have them, find them in the conversation (addressing, introductions, \"Smith, good morning\") and use them consistently; \"Speaker 1\" only when the name is really not said. Leave out fillers (uh, um, hm at the start of a sentence), otherwise transcribe word for word.";

    public sealed class PartResult
    {
        public string Text = "";
        public bool Incomplete;
        public string Why = "";
        public bool Refused;
    }

    public static string Transcribe(AppDatabase db, Meeting m)
    {
        if (m == null) throw new BusinessException("No meeting.");
        if (m.Audio == null || !m.Audio.HasAnyRevision()) throw new BusinessException("The meeting has no recording.");
        var c = MeetingCases.First(m);
        var tenant = MeetingCases.TenantOf(m);
        english = !Lang.CsOf(tenant);
        var prompt = AiService.PromptOf(db, tenant, Transcript);
        var model = prompt == null ? null : AiService.ModelOf(db, tenant, prompt);
        if (prompt == null || model == null) throw new BusinessException(App.Translations.AiNotSetUp);
        if (string.IsNullOrWhiteSpace(model.Provider) || model.Provider.Trim().ToUpperInvariant() == AiService.Anthropic)
            throw new BusinessException("The model of TRANSCRIPT must hear audio: the AI gateway (provider OPENAI) or Gemini directly (provider GEMINI) - Claude does not hear audio.");
        var rev = m.Audio.GetLatestRevision();
        var bytes = rev.Content ?? Array.Empty<byte>();
        if (bytes.Length == 0) throw new BusinessException("The recording is empty.");
        var format = FormatOf(rev.FileName, bytes);
        if (format == null)
            throw new BusinessException($"The recording '{rev.FileName}' is not in a known audio format (mp3, m4a, wav, ogg, aac, flac, mp4, mov, webm). Convert it to MP3 and attach it again.");
        var isMp3 = format == "audio/mp3" || format == "audio/mpeg";
        var gemini = (model.Provider ?? "").Trim().ToUpperInvariant() == AiService.Gemini;
        partBytes = PartBytes;
        var duration = isMp3 ? AudioSplitter.Mp3DurationSeconds(bytes) : 0;
        var speakers = Speakers(m);

        List<AudioSplitter.AudioPart> parts = null;
        if (isMp3 && (duration > PartSeconds + CoverageToleranceSeconds || bytes.Length > partBytes))
            parts = AudioSplitter.SplitMp3(bytes, PartSeconds, partBytes);

        if (!isMp3 && bytes.Length > (gemini ? GeminiMaxBytes : 50 * 1024 * 1024))
            throw new BusinessException("The recording is over 50 MB and is not an MP3 that can be split automatically. Convert it to MP3 and attach it again.");

        string text; var incomplete = new List<string>(); var count = 1;
        if (parts != null && parts.Count > 1)
        {
            text = InParts(db, m, tenant, c, parts, format, speakers, incomplete);
            count = parts.Count;
        }
        else
            text = Whole(db, m, tenant, c, bytes, format, speakers, duration, isMp3, incomplete, ref count);
        var head = incomplete.Count == 0 ? "" : $"{IncompleteMarkEn} {string.Join("; ", incomplete.Distinct())}. Fill in the missing part by hand or transcribe again.\n\n";
        m.Transcript = head + text;
        return incomplete.Count == 0
            ? $"Transcript done ({count} {(count == 1 ? "part" : "parts")}). Now process it with AI (proposals)."
            : $"Transcript saved, but it is NOT COMPLETE ({string.Join("; ", incomplete.Distinct())}). Check it before you process it with AI.";
    }

    static string Whole(AppDatabase db, Meeting m, Tenant tenant, Case c, byte[] bytes, string format, string speakers, double duration, bool isMp3, List<string> incomplete, ref int count)
    {
        var whole = One(db, m, tenant, c, bytes, format, speakers, "", 0, duration, null);
        var over = Overshoot(whole.Text, duration);
        if (over.HasValue)
            throw new BusinessException($"Transcript rejected: it ends at {AudioSplitter.Clock(duration + over.Value)}, but the recording is only {AudioSplitter.Clock(duration)} long – the model wrote a conversation it did not hear. Nothing was saved; try again or paste the transcript by hand.");
        var gap = CoverageGap(whole.Text, duration);
        if (gap.HasValue && !whole.Incomplete && isMp3 && duration > PartSeconds)
        {
            var parts = AudioSplitter.SplitMp3(bytes, PartSeconds, partBytes);
            if (parts.Count > 1)
            {
                App.Log.Warning($"[Transcript] {m.Name}: the transcript ends {gap.Value:0} s before the end of {duration:0} s - again in {parts.Count} parts.");
                count = parts.Count;
                return InParts(db, m, tenant, c, parts, format, speakers, incomplete);
            }
        }
        if (gap.HasValue && !whole.Incomplete) { whole.Incomplete = true; whole.Why = $"the transcript ends {AudioSplitter.Clock(gap.Value)} before the end of the recording"; }
        if (whole.Incomplete) incomplete.Add(whole.Why);
        return whole.Text.Trim();
    }

    static string InParts(AppDatabase db, Meeting m, Tenant tenant, Case c, List<AudioSplitter.AudioPart> parts, string format, string speakers, List<string> incomplete)
    {
        var sb = new StringBuilder();
        string tail = null; var refused = 0; string lastRefusal = null;
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var label = $"{i + 1}/{parts.Count}";
            PartResult r;
            try { r = One(db, m, tenant, c, part.Bytes, format, speakers, PartContext(i + 1, parts.Count, part.StartSec, tail), part.StartSec, part.DurationSec, label); }
            catch (BusinessException ex) when (ex.Message.StartsWith(RefusedPrefix))
            {

                refused++; lastRefusal = ex.Message;
                r = new PartResult { Text = $"[Part {label} from {AudioSplitter.Clock(part.StartSec)}: the model refused to transcribe it – fill it in by hand.]",
                    Incomplete = true, Why = $"part {label} refused", Refused = true };
            }
            if (!r.Refused && !r.Incomplete && !PartCovered(r.Text, part.StartSec, part.DurationSec))
            {
                r.Incomplete = true; r.Why = $"part {label} does not reach its end";
            }
            if (r.Incomplete) incomplete.Add(r.Why);
            if (i > 0) sb.Append("\n\n");
            sb.Append(ToRecordingTime(r.Text, part.StartSec).Trim());
            tail = r.Refused ? null : Tail(r.Text, 1500);
            part.Bytes = null;
        }
        if (refused == parts.Count) throw new BusinessException(lastRefusal ?? "The model refused every part of the recording.");
        return sb.ToString().Trim();
    }

    const string RefusedPrefix = "Transcription refused: ";

    static PartResult One(AppDatabase db, Meeting m, Tenant tenant, Case c, byte[] audio, string format, string speakers, string partContext, double startSec, double durationSec, string label)
    {
        var values = new Dictionary<string, string>
        {
            ["participants"] = string.Join(", ", Participants(m).Select(p => p.Name)),
            ["meeting"] = m.Name ?? "",
            ["part"] = label ?? "",
        };
        var timeout = durationSec > 0 ? (int)Math.Min(900, Math.Max(180, 120 + durationSec / 10)) : 900;
        var r = AiService.Call(db, tenant, Transcript, values, c, timeoutSeconds: timeout, audio: audio, audioFormat: format,
            allowTruncated: true, reasoningEffort: ThinkingLevel, userSuffix: speakers + (TimestampContractEn) + partContext);
        m.AiCall = r.Log;
        if (!r.Ok)
        {
            var refusal = r.Error.Contains("ContentFiltered") || r.Error.Contains("declined");
            throw new BusinessException((refusal ? RefusedPrefix : "") + AiService.Friendly(r));
        }
        if (string.IsNullOrWhiteSpace(r.Text)) throw new BusinessException($"The transcript{(label == null ? "" : " of part " + label)} came back empty. Check that the recording has sound, or try again.");
        var res = new PartResult { Text = r.Text };
        if (r.Truncated) { res.Incomplete = true; res.Why = ((label == null ? "the transcript" : "part " + label) + " hit the model's output limit (Max tokens)"); }
        return res;
    }

    static string FormatOf(string fileName, byte[] bytes)
    {
        var ext = System.IO.Path.GetExtension(fileName ?? "");
        if (!string.IsNullOrEmpty(ext) && MimeByExtension.TryGetValue(ext, out var f)) return f;
        return AudioSplitter.SniffAudioMime(bytes);
    }

    static IEnumerable<(string Name, string Role)> Participants(Meeting m)
    {
        var leaders = MeetingCases.Of(m).Where(c => c.Owner != null).Select(c => c.Owner.Id).ToList();
        foreach (var e in m.Participants ?? new List<Employee>())
            yield return (e.Name, leaders.Contains(e.Id) ? "project leader" : (e.Discipline?.Name ?? "team"));
        foreach (var x in m.ContactParticipants ?? new List<Contact>())
            yield return (x.Name, x.Company?.Name ?? "guest");
    }

    public static string Speakers(Meeting m)
    {
        var list = Participants(m).Where(p => !string.IsNullOrWhiteSpace(p.Name)).ToList();
        if (english)
        {
            if (list.Count == 0) return "\n\nSPEAKERS: the participants are not known – label them Speaker 1, Speaker 2… the same way in the whole transcript.";
            return "\n\nSPEAKERS (write the names exactly like this): " + string.Join("; ", list.Select(p => $"{p.Name.Trim()} ({p.Role})"))
                + ". Assign a turn to a name only when the voice or the content makes it clear (addressing, introductions, role); otherwise Speaker 1, Speaker 2… the same way in the whole transcript. Never make up names.";
        }
        if (list.Count == 0) return "\n\nUse consistent speaker labels such as Speaker 1, Speaker 2.";
        return "\n\nSpeakers: " + string.Join("; ", list.Select(p => $"{p.Name.Trim()} ({p.Role})"))
            + ". Use a name only when supported by the voice or conversation. Otherwise use consistent numbered labels.";
    }

    public static string PartContext(int index, int count, double startSec, string previousTail)
    {
        var sb = new StringBuilder();
        sb.Append($"\n\nPART: this is part {index} of {count} of ONE recording and starts at {AudioSplitter.Clock(startSec)}. Transcribe only this part, all of it, to the last word; do not summarise.");
        if (index > 1 && !string.IsNullOrWhiteSpace(previousTail))
            sb.Append(" The previous part ended: \"").Append(previousTail.Replace("\"", "'")).Append("\"");
        return sb.ToString();
    }

    static readonly Regex LineStamp = new Regex(@"^\s*(?:[^\[\]\n]{1,80}?:\s*)??\[(?<t>\d{1,2}:\d{2}(?::\d{2})?)\]", RegexOptions.Multiline | RegexOptions.Compiled);

    public static double? LastTimestampSeconds(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var count = 0; double? max = null;
        foreach (Match x in LineStamp.Matches(text))
        {
            var bits = x.Groups["t"].Value.Split(':').Select(b => int.Parse(b, CultureInfo.InvariantCulture)).ToArray();
            var s = bits.Length == 3 ? bits[0] * 3600 + bits[1] * 60 + bits[2] : bits[0] * 60 + bits[1];
            count++;
            if (!max.HasValue || s > max.Value) max = s;
        }
        return count >= 3 ? max : null;
    }

    static double Tolerance(double duration) => Math.Max(CoverageToleranceSeconds, CoverageToleranceRatio * duration);

    public static double? CoverageGap(string text, double duration)
    {
        if (duration <= 0) return null;
        var last = LastTimestampSeconds(text);
        if (!last.HasValue) return null;
        var missing = duration - last.Value;
        return missing > Tolerance(duration) ? missing : (double?)null;
    }

    public static double? Overshoot(string text, double duration)
    {
        if (duration <= 0) return null;
        var last = LastTimestampSeconds(text);
        if (!last.HasValue) return null;
        var over = last.Value - duration;
        return over > Math.Max(OvershootToleranceSeconds, 0.1 * duration) ? over : (double?)null;
    }

    public static bool PartCovered(string text, double startSec, double durationSec)
    {
        if (durationSec <= 0) return true;
        var last = LastTimestampSeconds(text);
        if (!last.HasValue) return true;
        var t = Tolerance(durationSec);
        return last.Value >= durationSec - t || last.Value >= startSec + durationSec - t;
    }

    public static string ToRecordingTime(string text, double startSec)
    {
        if (string.IsNullOrEmpty(text) || startSec < 1) return text ?? "";
        var first = LineStamp.Match(text);
        if (!first.Success) return text;
        var firstSec = Seconds(first.Groups["t"].Value);
        if (firstSec >= startSec - Tolerance(startSec)) return text;
        return LineStamp.Replace(text, m =>
        {
            var g = m.Groups["t"];
            var abs = (int)Math.Round(Seconds(g.Value) + startSec);
            var stamp = abs >= 3600 ? $"{abs / 3600}:{abs % 3600 / 60:00}:{abs % 60:00}" : $"{abs / 60:00}:{abs % 60:00}";
            return m.Value.Substring(0, g.Index - m.Index) + stamp + m.Value.Substring(g.Index - m.Index + g.Length);
        });
    }

    static double Seconds(string t)
    {
        var bits = t.Split(':').Select(b => int.Parse(b, CultureInfo.InvariantCulture)).ToArray();
        return bits.Length == 3 ? bits[0] * 3600 + bits[1] * 60 + bits[2] : bits[0] * 60 + bits[1];
    }

    static string Tail(string text, int max) => string.IsNullOrEmpty(text) || text.Length <= max ? (text ?? "") : text.Substring(text.Length - max);
}
