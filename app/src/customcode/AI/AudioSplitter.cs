

namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Globalization;

public static class AudioSplitter
{
    public sealed class AudioPart
    {
        public byte[] Bytes;
        public double StartSec;
        public double DurationSec;
    }

    private static readonly int[,] BitratesKbps =
    {

        { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 },

        { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 },
    };

    private static readonly int[,] SampleRates =
    {
        { 44100, 48000, 32000, 0 },
        { 22050, 24000, 16000, 0 },
        { 11025, 12000, 8000, 0 },
    };

    public static List<AudioPart> SplitMp3(byte[] data, double maxSeconds, int maxBytes)
    {
        var parts = new List<AudioPart>();
        if (data == null || data.Length == 0)
            return parts;

        var pos = SkipId3(data);
        var partStart = pos;
        var partSeconds = 0.0;
        var totalSeconds = 0.0;
        var partStartSec = 0.0;
        var frames = 0;

        while (pos + 4 <= data.Length)
        {
            if (!FrameAt(data, pos, out var frameLength, out var frameSeconds))
            {
                pos++;
                continue;
            }
            if (pos + frameLength > data.Length)
                break;

            var wouldSeconds = partSeconds + frameSeconds;
            var wouldBytes = pos + frameLength - partStart;
            if (frames > 0 && (wouldSeconds > maxSeconds || wouldBytes > maxBytes))
            {
                parts.Add(NewPart(data, partStart, pos - partStart, partStartSec, partSeconds));
                partStart = pos;
                partStartSec = totalSeconds;
                partSeconds = 0;
            }

            pos += frameLength;
            partSeconds += frameSeconds;
            totalSeconds += frameSeconds;
            frames++;
        }

        if (frames == 0)
        {

            parts.Add(new AudioPart { Bytes = data, StartSec = 0, DurationSec = 0 });
            return parts;
        }

        if (pos > partStart)
            parts.Add(NewPart(data, partStart, pos - partStart, partStartSec, partSeconds));

        return parts;
    }

    public static string SniffAudioMime(byte[] data)
    {
        if (data == null || data.Length < 12) return null;

        if (data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F'
            && data[8] == 'W' && data[9] == 'A' && data[10] == 'V' && data[11] == 'E')
            return "audio/wav";
        if (data[0] == 'I' && data[1] == 'D' && data[2] == '3') return "audio/mp3";
        if (data[0] == 0xFF && (data[1] & 0xE0) == 0xE0) return "audio/mp3";
        if (data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p') return "audio/mp4";
        if (data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S') return "audio/ogg";
        if (data[0] == 'f' && data[1] == 'L' && data[2] == 'a' && data[3] == 'C') return "audio/flac";
        return null;
    }

    public static double Mp3DurationSeconds(byte[] data)
    {
        if (data == null || data.Length == 0) return 0;
        var pos = SkipId3(data);
        var seconds = 0.0;
        while (pos + 4 <= data.Length)
        {
            if (!FrameAt(data, pos, out var length, out var frameSeconds)) { pos++; continue; }
            if (pos + length > data.Length) break;
            pos += length;
            seconds += frameSeconds;
        }
        return Math.Round(seconds, 1);
    }

    public static string PartName(string fileName, int index)
    {
        var ext = System.IO.Path.GetExtension(fileName ?? "");
        if (string.IsNullOrEmpty(ext)) ext = ".mp3";
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName ?? "");
        if (string.IsNullOrEmpty(stem)) stem = "recording";
        return $"{stem}-part{index}{ext}";
    }

    public static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ((int)t.TotalMinutes).ToString(CultureInfo.InvariantCulture) + ":" + t.Seconds.ToString("00", CultureInfo.InvariantCulture);
    }

    private static AudioPart NewPart(byte[] data, int offset, int length, double startSec, double durationSec)
    {
        var bytes = new byte[length];
        Buffer.BlockCopy(data, offset, bytes, 0, length);
        return new AudioPart { Bytes = bytes, StartSec = startSec, DurationSec = durationSec };
    }

    private static int SkipId3(byte[] data)
    {
        if (data.Length > 10 && data[0] == 'I' && data[1] == 'D' && data[2] == '3')
        {
            var size = (data[6] & 0x7F) << 21 | (data[7] & 0x7F) << 14 | (data[8] & 0x7F) << 7 | (data[9] & 0x7F);
            var end = 10 + size;
            return end < data.Length ? end : data.Length;
        }
        return 0;
    }

    private static bool FrameAt(byte[] data, int pos, out int frameLength, out double seconds)
    {
        frameLength = 0;
        seconds = 0;
        if (pos + 4 > data.Length) return false;
        if (data[pos] != 0xFF || (data[pos + 1] & 0xE0) != 0xE0) return false;

        var versionBits = (data[pos + 1] >> 3) & 0x03;
        var layerBits = (data[pos + 1] >> 1) & 0x03;
        if (versionBits == 1 || layerBits != 1) return false;

        var bitrateIndex = (data[pos + 2] >> 4) & 0x0F;
        var sampleIndex = (data[pos + 2] >> 2) & 0x03;
        var padding = (data[pos + 2] >> 1) & 0x01;
        if (bitrateIndex == 0 || bitrateIndex == 15 || sampleIndex == 3) return false;

        var isMpeg1 = versionBits == 3;
        var bitrate = BitratesKbps[isMpeg1 ? 0 : 1, bitrateIndex] * 1000;
        var sampleRateRow = versionBits == 3 ? 0 : versionBits == 2 ? 1 : 2;
        var sampleRate = SampleRates[sampleRateRow, sampleIndex];
        if (bitrate == 0 || sampleRate == 0) return false;

        var samplesPerFrame = isMpeg1 ? 1152 : 576;
        frameLength = samplesPerFrame / 8 * bitrate / sampleRate + padding;
        if (frameLength < 24) return false;

        seconds = (double)samplesPerFrame / sampleRate;
        return true;
    }
}
