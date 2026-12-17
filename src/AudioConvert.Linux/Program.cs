#nullable enable
using AudioConvert;
using Avalonia;

namespace AudioConvertLinux;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            switch (args[0])
            {
                case "--selftest":
                {
                    var dir = args.Length > 1 ? args[1]
                        : Path.Combine(AppContext.BaseDirectory, "selftest");
                    var lines = new List<string>();
                    int code;
                    try
                    {
                        code = Converter.SelfTestAsync(dir, s =>
                        {
                            Console.WriteLine(s);
                            lock (lines) lines.Add(s);
                        }).GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("SELFTEST EXCEPTION: " + ex);
                        lines.Add("SELFTEST EXCEPTION: " + ex);
                        code = 3;
                    }
                    try
                    {
                        Directory.CreateDirectory(dir);
                        File.WriteAllLines(Path.Combine(dir, "selftest.log"), lines);
                    }
                    catch { }
                    return code;
                }
                case "--help":
                case "-h":
                    Console.WriteLine(Cli.HelpText);
                    return 0;
                case "--version":
                    Console.WriteLine("audio-convert 1.0.0");
                    return 0;
                case "convert":
                    return Cli.Run(args.Skip(1).ToArray()).GetAwaiter().GetResult();
                default:
                    if (!args[0].StartsWith("-") && File.Exists(args[0]))
                        return Cli.Run(args).GetAwaiter().GetResult();
                    Console.Error.WriteLine("未知参数:" + args[0] + "\n" + Cli.HelpText);
                    return 2;
            }
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}

public static class Cli
{
    public const string HelpText = """
        audio-convert 1.0.0 — 音频格式转换(主流格式互转)

        用法:
          audio-convert                      打开图形界面
          audio-convert convert <文件...> -f <格式> [选项]
          audio-convert <文件...> -f <格式> [选项]
          audio-convert --selftest [目录]    自检全部格式互转

        格式: mp3 wav flac m4a aac ogg opus wma aiff alac amr ac3
        选项:
          -f, --format <格式>     输出格式(默认 mp3)
          -o, --output <目录>     输出目录(默认当前目录)
          --bitrate <kbps>        有损码率(默认自动匹配源文件)
          --bit-depth <16|24|32>  WAV/AIFF 位深(默认自动匹配)
          --sample-rate <Hz>      采样率(默认保持原样)
          --channels <1|2>        声道(默认保持原样)
          --no-cover              不保留封面与标签
          --overwrite             同名覆盖(默认自动加序号)
        """;

    public static async Task<int> Run(string[] args)
    {
        var files = new List<string>();
        string formatId = "mp3";
        string outDir = Directory.GetCurrentDirectory();
        int? bitrate = null, bitDepth = null;
        int sampleRate = 0, channels = 0;
        bool keepCover = true, overwrite = false;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (a)
            {
                case "-f": case "--format": formatId = Next().ToLowerInvariant(); break;
                case "-o": case "--output": outDir = Next(); break;
                case "--bitrate": bitrate = int.Parse(Next()); break;
                case "--bit-depth": bitDepth = int.Parse(Next()); break;
                case "--sample-rate": sampleRate = int.Parse(Next()); break;
                case "--channels": channels = int.Parse(Next()); break;
                case "--no-cover": keepCover = false; break;
                case "--overwrite": overwrite = true; break;
                default:
                    if (Directory.Exists(a))
                        files.AddRange(Directory.EnumerateFiles(a, "*.*", SearchOption.AllDirectories)
                            .Where(f => Formats.InputExts.Contains(Path.GetExtension(f))));
                    else files.Add(a);
                    break;
            }
        }
        var format = Formats.All.FirstOrDefault(f => f.Id == formatId);
        if (format == null)
        {
            Console.Error.WriteLine($"不支持的格式:{formatId}\n可用:{string.Join(" ", Formats.All.Select(f => f.Id))}");
            return 2;
        }
        if (files.Count == 0)
        {
            Console.Error.WriteLine("没有输入文件\n" + HelpText);
            return 2;
        }
        if (FfmpegLocator.Ffmpeg == null)
        {
            Console.Error.WriteLine("找不到 ffmpeg,请先安装: sudo apt install ffmpeg");
            return 1;
        }
        Directory.CreateDirectory(outDir);
        int ok = 0, fail = 0;
        foreach (var file in files)
        {
            if (!File.Exists(file))
            {
                Console.Error.WriteLine($"✗ {file}:文件不存在");
                fail++;
                continue;
            }
            var probe = await Converter.ProbeAsync(file);
            if (!probe.Ok)
            {
                Console.Error.WriteLine($"✗ {Path.GetFileName(file)}:{probe.Error}");
                fail++;
                continue;
            }
            var baseOpt = new ConvertOptions
            {
                Format = format, SampleRate = sampleRate, Channels = channels,
                KeepCoverAndTags = keepCover
            };
            ConvertOptions opt;
            string desc;
            if (bitrate == null && bitDepth == null)
            {
                opt = Converter.AutoMatch(baseOpt, probe, out desc);
            }
            else
            {
                opt = baseOpt;
                if (bitrate != null) opt.BitrateKbps = bitrate.Value;
                if (bitDepth != null) opt.BitDepth = bitDepth.Value;
                desc = bitrate != null ? bitrate + " kbps" : bitDepth + " 位";
            }
            var name = Path.GetFileNameWithoutExtension(file);
            var output = Path.Combine(outDir, name + "." + format.Ext);
            bool sameAsInput = string.Equals(Path.GetFullPath(output),
                Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);
            if (sameAsInput || (!overwrite && File.Exists(output)))
            {
                for (int n = 1; ; n++)
                {
                    output = Path.Combine(outDir, $"{name} ({n}).{format.Ext}");
                    if (!File.Exists(output)) break;
                }
            }
            Console.WriteLine($"{Path.GetFileName(file)} → {Path.GetFileName(output)}({desc})");
            var result = await Converter.ConvertAsync(file, output, opt, probe,
                null, s => Console.WriteLine("  " + s), default);
            foreach (var note in result.Notes) Console.WriteLine("  " + note);
            if (result.Ok)
            {
                ok++;
                Console.WriteLine($"✓ 完成 {new FileInfo(output).Length / 1024.0:0} KB");
            }
            else
            {
                fail++;
                Console.Error.WriteLine($"✗ 失败:{result.Error}");
            }
        }
        Console.WriteLine($"成功 {ok},失败 {fail}");
        return fail == 0 ? 0 : 1;
    }
}
