#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.Json;

namespace AudioConvert;

/// <summary>一个可输出的音频格式。</summary>
public sealed class AudioFormat
{
    public string Id = "";
    public string Name = "";          // 卡片大字
    public string Ext = "";           // 扩展名(不带点)
    public string Tag = "";           // 卡片小字说明
    public bool Lossless;
    public bool SupportsCover;        // 能否写入封面图(attached pic)
    public int MaxSampleRate;         // 0 = 不限
    public int MaxBitrateKbps;        // 有损格式码率上限,0 = 不限/不适用
    public int MonoMaxBitrateKbps;    // 单声道时的码率上限(0 = 同上)
    public string QualityKind = "";   // bitrate / bitdepth / compression / fixed
}

public sealed class ConvertOptions
{
    public AudioFormat Format = Formats.All[0];
    public int BitrateKbps = 320;     // 有损
    public int BitDepth = 16;         // wav/aiff:16/24/32
    public bool MaxCompression;       // flac/wavpack 最高压缩
    public int SampleRate;            // 0 = 保持原样
    public int Channels;              // 0 = 保持,1 = 单声道,2 = 立体声
    public bool KeepCoverAndTags = true;
}

public sealed class ProbeInfo
{
    public double DurationSec;
    public string Codec = "";
    public int SampleRate;
    public int Channels;
    public bool HasCover;
    public int BitRateKbps;       // 源文件码率(0 = 未知)
    public int BitsPerSample;     // 源位深(0 = 未知/有损)
    public bool Ok;
    public string Error = "";
}

public static class Formats
{
    public static readonly AudioFormat[] All =
    {
        new() { Id="mp3",  Name="MP3",  Ext="mp3",  Tag="通用",       SupportsCover=true,  MaxSampleRate=48000,  MaxBitrateKbps=320, QualityKind="bitrate" },
        new() { Id="wav",  Name="WAV",  Ext="wav",  Tag="无损",       Lossless=true,        MaxSampleRate=384000, QualityKind="bitdepth" },
        new() { Id="flac", Name="FLAC", Ext="flac", Tag="无损",       Lossless=true,        SupportsCover=true,  MaxSampleRate=655350, QualityKind="compression" },
        new() { Id="m4a",  Name="M4A",  Ext="m4a",  Tag="AAC",        SupportsCover=true,  MaxSampleRate=96000,  MaxBitrateKbps=320, MonoMaxBitrateKbps=160, QualityKind="bitrate" },
        new() { Id="aac",  Name="AAC",  Ext="aac",  Tag="裸流",       MaxSampleRate=96000,  MaxBitrateKbps=320, MonoMaxBitrateKbps=160, QualityKind="bitrate" },
        new() { Id="ogg",  Name="OGG",  Ext="ogg",  Tag="Vorbis",     MaxSampleRate=192000, MaxBitrateKbps=500, MonoMaxBitrateKbps=224, QualityKind="bitrate" },
        new() { Id="opus", Name="OPUS", Ext="opus", Tag="高压缩",     MaxSampleRate=48000,  MaxBitrateKbps=320, MonoMaxBitrateKbps=256, QualityKind="bitrate" },
        new() { Id="wma",  Name="WMA",  Ext="wma",  Tag="微软",  MaxSampleRate=48000,  MaxBitrateKbps=192, QualityKind="bitrate" },
        new() { Id="aiff", Name="AIFF", Ext="aiff", Tag="无损",       Lossless=true,        MaxSampleRate=384000, QualityKind="bitdepth" },
        new() { Id="alac", Name="ALAC", Ext="m4a",  Tag="苹果无损",   Lossless=true,        SupportsCover=true,  MaxSampleRate=384000, QualityKind="fixed" },
        new() { Id="amr",  Name="AMR",  Ext="amr",  Tag="录音",       MaxSampleRate=8000,   QualityKind="fixed" },
        new() { Id="ac3",  Name="AC3",  Ext="ac3",  Tag="杜比",       MaxSampleRate=48000,  MaxBitrateKbps=640, QualityKind="bitrate" },
    };

    public static AudioFormat ById(string id) =>
        All.FirstOrDefault(f => f.Id == id) ?? All[0];

    /// <summary>可拖入/选择的输入扩展名(音频 + 常见视频,视频取音轨)。</summary>
    public static readonly HashSet<string> InputExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3",".wav",".flac",".m4a",".aac",".ogg",".oga",".opus",".wma",".aiff",".aif",
        ".amr",".ac3",".eac3",".dts",".mka",".ape",".wv",".tta",".dsf",".dff",".caf",".au",
        ".mp2",".mpc",".shn",".tak",".w64",".spx",".gsm",".ra",".mid",".midi",
        ".mp4",".mkv",".mov",".avi",".webm",".flv",".ts",".m4v",".wmv",".3gp"
    };
}

public static class FfmpegLocator
{
    static string? _ffmpeg;
    static string? _ffprobe;

    static IEnumerable<string> CandidateDirs()
    {
        var env = Environment.GetEnvironmentVariable("AUDIO_FFMPEG_DIR");
        if (!string.IsNullOrWhiteSpace(env)) yield return env;
        var exeDir = AppContext.BaseDirectory;
        yield return Path.Combine(exeDir, "tools", "ffmpeg");
        yield return Path.Combine(exeDir, "ffmpeg");
        yield return exeDir;
        // 工位上与歌曲软件并排时的兜底
        var parent = Directory.GetParent(exeDir.TrimEnd(Path.DirectorySeparatorChar))?.FullName;
        if (parent != null)
            yield return Path.Combine(parent, "歌曲MP3-MP4-软件版", "tools", "ffmpeg");
    }

    static string? Find(string name)
    {
        var exe = name + ".exe"; // net48 只跑 Windows
        foreach (var dir in CandidateDirs())
        {
            var p = Path.Combine(dir, exe);
            if (File.Exists(p)) return p;
        }
        // PATH
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var p = Path.Combine(dir.Trim(), exe);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static string? Ffmpeg => _ffmpeg ??= Find("ffmpeg");
    public static string? Ffprobe => _ffprobe ??= Find("ffprobe");
}

public static class Converter
{
    static ProcessStartInfo Psi(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        psi.Arguments = string.Join(" ", args.Select(Compat.QuoteArg));
        return psi;
    }

    static int GetInt(JsonElement el, string key)
    {
        if (!el.TryGetProperty(key, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var m)) return m;
        return 0;
    }

    public static async Task<ProbeInfo> ProbeAsync(string file, CancellationToken ct = default)
    {
        var info = new ProbeInfo();
        var ffprobe = FfmpegLocator.Ffprobe;
        if (ffprobe == null)
        {
            // 没有 ffprobe:用 ffmpeg -i 粗探时长
            var ffmpeg = FfmpegLocator.Ffmpeg;
            if (ffmpeg == null) { info.Error = "找不到 ffmpeg"; return info; }
            try
            {
                using var p = Process.Start(Psi(ffmpeg, new[] { "-hide_banner", "-i", file }))!;
                p.StandardInput.Close();
                var err = await p.StandardError.ReadToEndAsync(ct);
                await p.WaitForExitAsync(ct);
                var m = System.Text.RegularExpressions.Regex.Match(err, @"Duration:\s*(\d+):(\d+):([\d.]+)");
                if (m.Success)
                {
                    info.DurationSec = int.Parse(m.Groups[1].Value) * 3600
                                     + int.Parse(m.Groups[2].Value) * 60
                                     + double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                    info.Ok = err.Contains("Audio:");
                    info.HasCover = err.Contains("attached pic");
                }
                if (!info.Ok) info.Error = "无法识别的音频文件";
            }
            catch (Exception ex) { info.Error = ex.Message; }
            return info;
        }
        try
        {
            var args = new[]
            {
                "-v", "error", "-show_entries",
                "format=duration,bit_rate:stream=codec_type,codec_name,sample_rate,channels,bits_per_raw_sample,bits_per_sample,bit_rate:stream_disposition=attached_pic",
                "-of", "json", file
            };
            using var p = Process.Start(Psi(ffprobe, args))!;
            p.StandardInput.Close();
            var outText = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            using var doc = JsonDocument.Parse(outText);
            var root = doc.RootElement;
            if (root.TryGetProperty("format", out var fmt) &&
                fmt.TryGetProperty("duration", out var dur) &&
                double.TryParse(dur.GetString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var d))
                info.DurationSec = d;
            if (root.TryGetProperty("format", out var fmt2) &&
                fmt2.TryGetProperty("bit_rate", out var br) &&
                long.TryParse(br.GetString(), out var brv) && brv > 0)
                info.BitRateKbps = (int)Math.Round(brv / 1000.0);
            if (root.TryGetProperty("streams", out var streams))
            {
                foreach (var s in streams.EnumerateArray())
                {
                    var type = s.TryGetProperty("codec_type", out var t) ? t.GetString() : "";
                    if (type == "audio" && info.Codec == "")
                    {
                        info.Codec = s.TryGetProperty("codec_name", out var c) ? c.GetString() ?? "" : "";
                        if (s.TryGetProperty("sample_rate", out var sr))
                            int.TryParse(sr.GetString(), out info.SampleRate);
                        if (s.TryGetProperty("channels", out var ch) && ch.ValueKind == JsonValueKind.Number)
                            info.Channels = ch.GetInt32();
                        foreach (var key in new[] { "bits_per_raw_sample", "bits_per_sample" })
                        {
                            int bpv = GetInt(s, key);
                            if (bpv > 0) { info.BitsPerSample = bpv; break; }
                        }
                        // 音频流码率优先(格式总码率会被封面图体积带偏)
                        if (s.TryGetProperty("bit_rate", out var sbr) &&
                            long.TryParse(sbr.GetString(), out var sbrv) && sbrv > 0)
                            info.BitRateKbps = (int)Math.Round(sbrv / 1000.0);
                    }
                    if (type == "video" && s.TryGetProperty("disposition", out var disp) &&
                        disp.TryGetProperty("attached_pic", out var ap) &&
                        ap.ValueKind == JsonValueKind.Number && ap.GetInt32() == 1)
                        info.HasCover = true;
                }
            }
            info.Ok = info.Codec != "";
            if (!info.Ok) info.Error = "没有音频轨道";
        }
        catch (Exception ex) { info.Error = ex.Message; }
        return info;
    }

    static readonly HashSet<string> LosslessCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "flac", "alac", "wavpack", "tta", "ape", "dsd_lsbf", "dsd_msbf",
        "pcm_s16le", "pcm_s24le", "pcm_s32le", "pcm_f32le", "pcm_s16be",
        "pcm_s24be", "pcm_s32be", "pcm_u8", "mlp", "truehd"
    };

    public static bool IsLosslessSource(ProbeInfo p) =>
        LosslessCodecs.Contains(p.Codec) || p.Codec.StartsWith("pcm_", StringComparison.OrdinalIgnoreCase);

    /// <summary>按源文件自动匹配音质:有损源不虚胖、无损源给满、位深跟源走。</summary>
    public static ConvertOptions AutoMatch(ConvertOptions baseOpt, ProbeInfo probe, out string description)
    {
        var o = new ConvertOptions
        {
            Format = baseOpt.Format,
            BitrateKbps = baseOpt.BitrateKbps,
            BitDepth = baseOpt.BitDepth,
            MaxCompression = baseOpt.MaxCompression,
            SampleRate = baseOpt.SampleRate,
            Channels = baseOpt.Channels,
            KeepCoverAndTags = baseOpt.KeepCoverAndTags,
        };
        var f = o.Format;
        bool losslessSrc = IsLosslessSource(probe);
        switch (f.QualityKind)
        {
            case "bitrate":
            {
                int[] steps = { 64, 96, 128, 160, 192, 256, 320 };
                int target;
                if (losslessSrc || probe.BitRateKbps <= 0)
                {
                    target = 320;
                    description = losslessSrc ? "无损源 → 320 kbps" : "源码率未知 → 320 kbps";
                }
                else
                {
                    // 取不低于源码率的最小标准档(源 200k -> 256k 不降质;源 128k -> 128k 不虚胖)
                    target = steps.Where(x => x >= probe.BitRateKbps - 4).DefaultIfEmpty(320).First();
                    description = $"源 {probe.BitRateKbps} kbps → {target} kbps";
                }
                if (f.MaxBitrateKbps > 0) target = Math.Min(target, f.MaxBitrateKbps);
                o.BitrateKbps = target;
                break;
            }
            case "bitdepth":
            {
                int depth = probe.BitsPerSample >= 32 ? 32
                          : probe.BitsPerSample >= 24 ? 24 : 16;
                o.BitDepth = depth;
                description = losslessSrc && probe.BitsPerSample > 0
                    ? $"源 {probe.BitsPerSample} 位 → {depth} 位"
                    : $"→ {depth} 位";
                break;
            }
            case "compression":
                o.MaxCompression = false;
                description = "无损标准压缩";
                break;
            default:
                description = f.Id == "amr" ? "12.2 kbps · 8 kHz 单声道" : "无损";
                break;
        }
        return o;
    }

    /// <summary>按选项拼 ffmpeg 参数(不含 -i 输入与输出路径)。notes 记录被钳制的设置。</summary>
    public static List<string> BuildArgs(ConvertOptions o, bool withCover, List<string> notes, int inputChannels = 0)
    {
        var f = o.Format;
        var args = new List<string> { "-map", "0:a:0" };
        if (withCover)
        {
            args.AddRange(new[] { "-map", "0:v:0?", "-c:v", "copy", "-disposition:v", "attached_pic" });
        }
        if (o.KeepCoverAndTags)
            args.AddRange(new[] { "-map_metadata", "0" });
        else
            args.AddRange(new[] { "-map_metadata", "-1" });

        int rate = o.SampleRate;
        if (f.Id == "amr") rate = 8000;
        if (rate > 0 && f.MaxSampleRate > 0 && rate > f.MaxSampleRate)
        {
            notes.Add($"{f.Name} 采样率最高 {f.MaxSampleRate} Hz,已从 {rate} 调整");
            rate = f.MaxSampleRate;
        }
        int channels = o.Channels;
        if (f.Id == "amr") channels = 1;

        int kbps = o.BitrateKbps;
        int effChannels = channels > 0 ? channels : inputChannels;
        int maxKbps = (effChannels == 1 && f.MonoMaxBitrateKbps > 0)
            ? f.MonoMaxBitrateKbps : f.MaxBitrateKbps;
        if (maxKbps > 0 && kbps > maxKbps)
        {
            notes.Add($"{f.Name}{(effChannels == 1 ? " 单声道" : "")}码率最高 {maxKbps} kbps,已从 {kbps} 调整");
            kbps = maxKbps;
        }

        switch (f.Id)
        {
            case "mp3":
                args.AddRange(new[] { "-c:a", "libmp3lame", "-b:a", kbps + "k", "-id3v2_version", "3" });
                break;
            case "wav":
                args.AddRange(new[] { "-c:a", o.BitDepth switch { 24 => "pcm_s24le", 32 => "pcm_f32le", _ => "pcm_s16le" } });
                break;
            case "aiff":
                args.AddRange(new[] { "-c:a", o.BitDepth switch { 24 => "pcm_s24be", 32 => "pcm_s32be", _ => "pcm_s16be" } });
                break;
            case "flac":
                args.AddRange(new[] { "-c:a", "flac", "-compression_level", o.MaxCompression ? "12" : "5" });
                break;
            case "m4a":
                args.AddRange(new[] { "-c:a", "aac", "-b:a", kbps + "k" });
                break;
            case "aac":
                args.AddRange(new[] { "-c:a", "aac", "-b:a", kbps + "k", "-f", "adts" });
                break;
            case "ogg":
                args.AddRange(new[] { "-c:a", "libvorbis", "-b:a", kbps + "k" });
                break;
            case "opus":
                args.AddRange(new[] { "-c:a", "libopus", "-b:a", kbps + "k" });
                break;
            case "wma":
                args.AddRange(new[] { "-c:a", "wmav2", "-b:a", kbps + "k" });
                break;
            case "alac":
                args.AddRange(new[] { "-c:a", "alac" });
                break;
            case "amr":
                args.AddRange(new[] { "-c:a", "libopencore_amrnb", "-b:a", "12.2k" });
                break;
            case "ac3":
                args.AddRange(new[] { "-c:a", "ac3", "-b:a", kbps + "k" });
                break;
        }
        if (rate > 0) args.AddRange(new[] { "-ar", rate.ToString() });
        if (channels > 0) args.AddRange(new[] { "-ac", channels.ToString() });
        return args;
    }

    public sealed class Result
    {
        public bool Ok;
        public string Error = "";
        public List<string> Notes = new();
    }

    /// <summary>转换一个文件。先写临时文件,成功再挪到目标,失败不留半成品、不动原文件。</summary>
    public static async Task<Result> ConvertAsync(
        string input, string output, ConvertOptions o, ProbeInfo probe,
        IProgress<double>? progress, Action<string>? log, CancellationToken ct)
    {
        var res = new Result();
        var ffmpeg = FfmpegLocator.Ffmpeg;
        if (ffmpeg == null) { res.Error = "找不到 ffmpeg,请确认 tools\\ffmpeg 文件夹完整"; return res; }

        var outDir = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(outDir);
        var tmp = Path.Combine(outDir,
            "." + Path.GetFileNameWithoutExtension(output) + ".converting-" +
            Guid.NewGuid().ToString("N")[..8] + "." + o.Format.Ext);

        bool wantCover = o.KeepCoverAndTags && o.Format.SupportsCover && probe.HasCover;
        // 尝试顺序:带封面 -> (失败)不带封面
        foreach (var withCover in wantCover ? new[] { true, false } : new[] { false })
        {
            var notes = new List<string>();
            var args = new List<string>
            {
                "-hide_banner", "-nostdin", "-y", "-i", input,
            };
            args.AddRange(BuildArgs(o, withCover, notes, probe.Channels));
            args.AddRange(new[] { "-progress", "pipe:1", "-nostats", tmp });
            foreach (var n in notes) if (!res.Notes.Contains(n)) res.Notes.Add(n);

            var stderr = new StringBuilder();
            int exit;
            try
            {
                using var p = Process.Start(Psi(ffmpeg, args))!;
                p.StandardInput.Close();
                var errTask = Task.Run(async () =>
                {
                    string? line;
                    while ((line = await p.StandardError.ReadLineAsync()) != null)
                    {
                        lock (stderr) { if (stderr.Length < 20000) stderr.AppendLine(line); }
                    }
                });
                using var reg = ct.Register(() =>
                {
                    try { Compat.KillTree(p); } catch { }
                });
                string? line;
                while ((line = await p.StandardOutput.ReadLineAsync()) != null)
                {
                    if (progress != null && probe.DurationSec > 0 &&
                        line.StartsWith("out_time_ms=") &&
                        long.TryParse(line["out_time_ms=".Length..], out var us) && us > 0)
                    {
                        progress.Report(Compat.Clamp(us / 1_000_000.0 / probe.DurationSec, 0, 1));
                    }
                }
                await p.WaitForExitAsync();
                await errTask;
                exit = p.ExitCode;
            }
            catch (Exception ex)
            {
                TryDelete(tmp);
                res.Error = ex.Message;
                return res;
            }

            if (ct.IsCancellationRequested)
            {
                TryDelete(tmp);
                res.Error = "已取消";
                return res;
            }
            if (exit == 0 && File.Exists(tmp) && new FileInfo(tmp).Length > 0)
            {
                try
                {
                    if (File.Exists(output)) File.Delete(output);
                    File.Move(tmp, output);
                }
                catch (Exception ex)
                {
                    TryDelete(tmp);
                    res.Error = "写入目标文件失败:" + ex.Message;
                    return res;
                }
                if (wantCover && !withCover)
                    res.Notes.Add("封面未能写入该文件,已只保留音频与标签");
                progress?.Report(1);
                res.Ok = true;
                return res;
            }
            TryDelete(tmp);
            res.Error = LastErrorLine(stderr.ToString());
            if (withCover && wantCover)
            {
                log?.Invoke("带封面转换失败,自动重试不带封面…");
                continue;
            }
            return res;
        }
        return res;
    }

    static string LastErrorLine(string stderr)
    {
        var lines = stderr.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        // 优先挑像错误的行
        var err = lines.LastOrDefault(l =>
            l.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("Invalid", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("Unknown encoder", StringComparison.OrdinalIgnoreCase) ||
            l.Contains("not supported", StringComparison.OrdinalIgnoreCase));
        return err ?? lines.LastOrDefault() ?? "ffmpeg 转换失败";
    }

    static void TryDelete(string p)
    {
        try { if (File.Exists(p)) File.Delete(p); } catch { }
    }

    /// <summary>自检:生成测试音 -> 逐个格式转换 -> 转回 wav 核对。结果写日志文件。</summary>
    public static async Task<int> SelfTestAsync(string workDir, Action<string> log)
    {
        Directory.CreateDirectory(workDir);
        var ffmpeg = FfmpegLocator.Ffmpeg;
        log("ffmpeg: " + (ffmpeg ?? "找不到"));
        log("ffprobe: " + (FfmpegLocator.Ffprobe ?? "找不到"));
        if (ffmpeg == null) return 1;

        var srcWav = Path.Combine(workDir, "selftest-src.wav");
        // 带标签的 3 秒测试音
        using (var p = Process.Start(Psi(ffmpeg, new[]
        {
            "-hide_banner", "-nostdin", "-y",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=3:sample_rate=44100",
            "-metadata", "title=SelfTest", "-metadata", "artist=Muse",
            "-c:a", "pcm_s16le", srcWav
        }))!)
        {
            p.StandardInput.Close();
            await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (p.ExitCode != 0 || !File.Exists(srcWav)) { log("生成测试音失败"); return 1; }
        }
        var probe = await ProbeAsync(srcWav);
        log($"源文件探针: ok={probe.Ok} codec={probe.Codec} dur={probe.DurationSec:F2} sr={probe.SampleRate}");

        int fail = 0;
        foreach (var fmt in Formats.All)
        {
            var outFile = Path.Combine(workDir, "selftest-out." + fmt.Ext);
            if (fmt.Id == "alac") outFile = Path.Combine(workDir, "selftest-out-alac.m4a");
            var opt = new ConvertOptions { Format = fmt, BitrateKbps = 320 };
            var r = await ConvertAsync(srcWav, outFile, opt, probe, null, log, default);
            if (!r.Ok)
            {
                log($"FAIL {fmt.Name}: {r.Error}");
                fail++;
                continue;
            }
            var back = Path.Combine(workDir, "selftest-back-" + fmt.Id + ".wav");
            var probe2 = await ProbeAsync(outFile);
            var r2 = await ConvertAsync(outFile, back,
                new ConvertOptions { Format = Formats.ById("wav") }, probe2, null, log, default);
            var size = new FileInfo(outFile).Length;
            log($"{(r2.Ok ? "OK  " : "FAIL")} {fmt.Name,-5} -> .{fmt.Ext} {size} 字节 codec={probe2.Codec} dur={probe2.DurationSec:F2} 转回WAV={(r2.Ok ? "成功" : r2.Error)}" +
                (r.Notes.Count > 0 ? " | " + string.Join("; ", r.Notes) : ""));
            if (!r2.Ok) fail++;
        }
        // 封面 + 标签保留测试:造一首带封面的 MP3,转到支持封面的格式
        var coverSrc = Path.Combine(workDir, "selftest-cover-src.mp3");
        using (var p = Process.Start(Psi(ffmpeg, new[]
        {
            "-hide_banner", "-nostdin", "-y",
            "-f", "lavfi", "-i", "sine=frequency=660:duration=2:sample_rate=44100",
            "-f", "lavfi", "-i", "color=c=purple:s=200x200:d=0.1",
            "-map", "0:a", "-map", "1:v", "-c:a", "libmp3lame", "-b:a", "192k",
            "-c:v", "mjpeg", "-disposition:v", "attached_pic",
            "-metadata", "title=CoverTest", "-metadata", "artist=Muse",
            "-id3v2_version", "3", coverSrc
        }))!)
        {
            p.StandardInput.Close();
            await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
        }
        var coverProbe = await ProbeAsync(coverSrc);
        log($"封面源: hasCover={coverProbe.HasCover} codec={coverProbe.Codec}");
        foreach (var id in new[] { "mp3", "flac", "m4a", "alac" })
        {
            var fmt = Formats.ById(id);
            var outFile = Path.Combine(workDir, "selftest-cover-" + id + "." + fmt.Ext);
            var r = await ConvertAsync(coverSrc, outFile,
                new ConvertOptions { Format = fmt }, coverProbe, null, log, default);
            var p2 = r.Ok ? await ProbeAsync(outFile) : new ProbeInfo();
            bool ok = r.Ok && p2.HasCover;
            log($"{(ok ? "OK  " : "FAIL")} 封面保留 {fmt.Name}: hasCover={p2.HasCover}" +
                (r.Ok ? "" : " " + r.Error));
            if (!ok) fail++;
        }
        // 自动匹配检查
        var cases = new (ProbeInfo p, string fmt, int expectKbps, int expectDepth)[]
        {
            (new ProbeInfo { Codec = "mp3", BitRateKbps = 128 }, "mp3", 128, 0),
            (new ProbeInfo { Codec = "mp3", BitRateKbps = 320 }, "m4a", 320, 0),
            (new ProbeInfo { Codec = "aac", BitRateKbps = 200 }, "mp3", 256, 0),
            (new ProbeInfo { Codec = "flac", BitRateKbps = 900 }, "mp3", 320, 0),
            (new ProbeInfo { Codec = "mp3", BitRateKbps = 128 }, "wma", 128, 0),
            (new ProbeInfo { Codec = "flac", BitsPerSample = 24 }, "wav", 0, 24),
            (new ProbeInfo { Codec = "mp3", BitRateKbps = 320 }, "wav", 0, 16),
        };
        foreach (var (p, fmtId, expK, expD) in cases)
        {
            var o = AutoMatch(new ConvertOptions { Format = Formats.ById(fmtId) }, p, out var desc);
            bool ok = (expK == 0 || o.BitrateKbps == expK) && (expD == 0 || o.BitDepth == expD);
            log($"{(ok ? "OK  " : "FAIL")} 自动匹配 {p.Codec} {p.BitRateKbps}k/{p.BitsPerSample}位 -> {fmtId}: {desc}");
            if (!ok) fail++;
        }
        log(fail == 0 ? "SELFTEST ALL OK" : $"SELFTEST {fail} FAILED");
        return fail == 0 ? 0 : 2;
    }
}
