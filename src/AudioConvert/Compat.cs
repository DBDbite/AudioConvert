#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AudioConvert;

/// <summary>.NET Framework 4.8 兼容层：net8 有、net48 没有的 API 在此补齐。</summary>
internal static class Compat
{
    public static double Clamp(double value, double min, double max)
        => value < min ? min : value > max ? max : value;

    /// <summary>Windows 命令行参数引用（替代 ProcessStartInfo.ArgumentList 的自动转义）。</summary>
    public static string QuoteArg(string arg)
    {
        if (arg.Length == 0) return "\"\"";
        bool needQuote = false;
        foreach (var c in arg)
            if (c == ' ' || c == '\t' || c == '"') { needQuote = true; break; }
        if (!needQuote) return arg;
        var sb = new System.Text.StringBuilder();
        sb.Append('"');
        int backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
            }
            else
            {
                sb.Append('\\', backslashes);
                sb.Append(c);
            }
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>杀进程树（替代 Process.Kill(entireProcessTree: true)，net48 无此重载）。</summary>
    public static void KillTree(Process process)
    {
        try
        {
            if (process.HasExited) return;
            using var killer = Process.Start(new ProcessStartInfo("taskkill",
                "/PID " + process.Id + " /T /F")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            killer?.WaitForExit(3000);
        }
        catch { }
        try { if (!process.HasExited) process.Kill(); } catch { }
    }

}

internal static class CompatExtensions
{
    // string.Contains(string, StringComparison) 是 netstandard2.1+ API
    public static bool Contains(this string s, string value, StringComparison comparison)
        => s.IndexOf(value, comparison) >= 0;

    // Process.WaitForExitAsync 是 .NET 5+ API
    public static Task WaitForExitAsync(this Process process, CancellationToken ct = default)
    {
        if (process.HasExited) return Task.CompletedTask;
        var tcs = new TaskCompletionSource<object?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => tcs.TrySetResult(null);
        if (process.HasExited) tcs.TrySetResult(null);
        if (ct.CanBeCanceled)
            ct.Register(() => tcs.TrySetCanceled());
        return tcs.Task;
    }

    // StreamReader.ReadToEndAsync(CancellationToken) 是 .NET 5+ API；
    // net48 只能放弃等待（底层读继续），调用方随后杀进程收尾。
    public static async Task<string> ReadToEndAsync(this StreamReader reader, CancellationToken ct)
    {
        if (!ct.CanBeCanceled) return await reader.ReadToEndAsync();
        var read = reader.ReadToEndAsync();
        var cancel = Task.Delay(Timeout.Infinite, ct);
        if (await Task.WhenAny(read, cancel) == cancel)
            ct.ThrowIfCancellationRequested();
        return await read;
    }
}

public static class KeyValuePairCompat
{
    public static void Deconstruct<TKey, TValue>(this System.Collections.Generic.KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
    { key = pair.Key; value = pair.Value; }
}
