using System.IO;
using System.Windows;

namespace AudioConvert;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        // 隐藏自检:音频格式转换.exe --selftest [目录]
        if (e.Args.Length > 0 && e.Args[0] == "--selftest")
        {
            var dir = e.Args.Length > 1
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "selftest");
            var lines = new List<string>();
            int code;
            try
            {
                code = await Converter.SelfTestAsync(dir, s =>
                {
                    lock (lines) lines.Add(s);
                });
            }
            catch (Exception ex)
            {
                lines.Add("SELFTEST EXCEPTION: " + ex);
                code = 3;
            }
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "selftest.log"), lines);
            }
            catch { }
            Shutdown(code);
            return;
        }
        base.OnStartup(e);
    }
}
