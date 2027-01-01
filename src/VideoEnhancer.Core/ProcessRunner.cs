using System.Diagnostics;
using System.Text;

namespace VideoEnhancer.Core;

internal sealed class RunningProcess : IAsyncDisposable
{
    public Process Process { get; }
    private readonly CancellationTokenRegistration _registration;
    private readonly Task<string> _errors;
    private RunningProcess(Process p, CancellationToken token, Action<string>? trace)
    {
        Process = p;
        _registration = token.Register(Kill);
        _errors = DrainAsync(p.StandardError, trace);
    }
    public static RunningProcess Start(string exe, IEnumerable<string> args, CancellationToken token, bool stdin = false, string? workingDir = null, Action<string>? trace = null)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo { FileName = Path.GetFullPath(exe), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin,
            WorkingDirectory = workingDir ?? Path.GetDirectoryName(Path.GetFullPath(exe))! };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        var p = new Process { StartInfo = info };
        try { if (!p.Start()) throw new InvalidOperationException("İşlem başlatılamadı: " + exe); return new(p, token, trace); }
        catch { p.Dispose(); throw; }
    }
    private static async Task<string> DrainAsync(StreamReader reader, Action<string>? trace)
    {
        var last = new Queue<string>();
        string? line;
        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Length > 1000) line = line[..1000];
            last.Enqueue(line); if (last.Count > 10) last.Dequeue();
            if (trace != null) trace(line);
        }
        return string.Join(Environment.NewLine,last);
    }
    public async Task EnsureSuccessAsync(CancellationToken token)
    {
        await Process.WaitForExitAsync(token).ConfigureAwait(false);
        var details = await _errors.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (Process.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(Process.StartInfo.FileName)} hata kodu {Process.ExitCode}.\n{details}");
    }
    private void Kill() { try { if (!Process.HasExited) Process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
    public async ValueTask DisposeAsync()
    {
        _registration.Dispose();
        Kill();
        try { await Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch { }
        try { await _errors.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        Process.Dispose();
    }
    public static async Task<string> CaptureAsync(string exe, IEnumerable<string> args, CancellationToken token, string? workingDir = null)
    {
        await using var p = Start(exe,args,token,workingDir:workingDir);
        var output = await p.Process.StandardOutput.ReadToEndAsync(token).ConfigureAwait(false);
        await p.EnsureSuccessAsync(token).ConfigureAwait(false);
        return output;
    }
}
