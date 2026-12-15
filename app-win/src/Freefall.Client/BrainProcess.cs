using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Freefall.Client.Win32;
using Freefall.Core;
using Freefall.Core.Localization;

namespace Freefall.Client;

public abstract record BrainOutcome
{
    public sealed record AlreadyRunning : BrainOutcome;
    public sealed record Started : BrainOutcome;
    public sealed record Failed(string Message) : BrainOutcome;
}

/// <summary>
/// Manages the local Python brain child process: starts it when nothing listens on the local port,
/// injects API keys only via process environment variables, writes logs to %LOCALAPPDATA%\Freefall\Logs\brain.log,
/// and binds the child to a Win32 Job Object (KILL_ON_JOB_CLOSE) so no orphan python process remains on crash.
/// </summary>
public sealed class BrainProcess : IDisposable
{
    private readonly object _gate = new();
    private Process? _process;
    private nint _jobHandle;

    public string? Spec { get; private set; }
    public TimeSpan StartTimeout { get; set; } = TimeSpan.FromSeconds(25);
    public BrainLaunch.InstallInfo? InstallOverride { get; set; }
    public string BaseDirectory { get; set; } = AppContext.BaseDirectory;
    public string LogPath { get; set; } = DefaultLogPath;
    public ResolvedLanguage Language { get; set; } = ResolvedLanguage.En;

    public bool Running
    {
        get
        {
            lock (_gate)
            {
                return _process is { HasExited: false };
            }
        }
    }

    public static string AppDataDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Freefall");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string DefaultLogPath
    {
        get
        {
            var dir = Path.Combine(AppDataDirectory, "Logs");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "brain.log");
        }
    }

    public static string InstallJsonPath => Path.Combine(AppDataDirectory, "brain.json");

    public static BrainLaunch.InstallInfo? ReadInstall()
    {
        try
        {
            if (!File.Exists(InstallJsonPath)) return null;
            return JsonSerializer.Deserialize<BrainLaunch.InstallInfo>(File.ReadAllText(InstallJsonPath));
        }
        catch
        {
            return null;
        }
    }

    public static IEnumerable<string> UvCandidates()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, ".local", "bin", "uv.exe");
        yield return Path.Combine(home, ".cargo", "bin", "uv.exe");
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Path.Combine(dir.Trim(), "uv.exe");
            yield return Path.Combine(dir.Trim(), "uv");
        }
    }

    public static bool IsListening(string host, int port)
    {
        try
        {
            var targetHost = host == "::1" ? "127.0.0.1" : host;
            using var client = new TcpClient();
            var task = client.ConnectAsync(targetHost, port);
            return task.Wait(200) && client.Connected;
        }
        catch
        {
            return false;
        }
    }

    public Task<BrainOutcome> EnsureAsync(string brainUrl, string providerSpec, IReadOnlyDictionary<string, string> keys) =>
        Task.Run(() => Ensure(brainUrl, providerSpec, keys));

    public BrainOutcome Ensure(string brainUrl, string providerSpec, IReadOnlyDictionary<string, string> keys)
    {
        var ep = BrainLaunch.LocalEndpoint(brainUrl);
        if (ep is null)
        {
            return new BrainOutcome.AlreadyRunning();
        }

        lock (_gate)
        {
            if (_process is { HasExited: false } && Spec != providerSpec)
            {
                StopLocked();
            }
            if (IsListening(ep.Value.Host, ep.Value.Port))
            {
                var mine = _process is { HasExited: false };
                return mine ? new BrainOutcome.Started() : new BrainOutcome.AlreadyRunning();
            }
            return StartLocked(ep.Value.Host, ep.Value.Port, providerSpec, keys);
        }
    }

    private BrainOutcome StartLocked(string host, int port, string providerSpec, IReadOnlyDictionary<string, string> keys)
    {
        BrainLaunch.LaunchCommand cmd;
        try
        {
            cmd = BrainLaunch.ResolveCommand(
                InstallOverride ?? ReadInstall(),
                BaseDirectory,
                UvCandidates(),
                host,
                port,
                providerSpec,
                File.Exists);
        }
        catch
        {
            return new BrainOutcome.Failed(BrainLaunch.NotInstalledMessageFor(Language));
        }

        var psi = new ProcessStartInfo
        {
            FileName = cmd.Executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in cmd.Arguments)
        {
            psi.ArgumentList.Add(arg);
        }
        foreach (var (k, v) in keys)
        {
            if (!string.IsNullOrEmpty(v))
            {
                psi.Environment[k] = v;
            }
        }
        psi.Environment["PYTHONUNBUFFERED"] = "1";

        Directory.CreateDirectory(Path.GetDirectoryName(LogPath) ?? AppDataDirectory);
        var logStream = new FileStream(LogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        var logWriter = new StreamWriter(logStream) { AutoFlush = true };

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (logWriter) { try { logWriter.WriteLine(e.Data); } catch { } }
            }
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (logWriter) { try { logWriter.WriteLine(e.Data); } catch { } }
            }
        };
        p.Exited += (_, _) =>
        {
            lock (logWriter) { try { logWriter.Dispose(); } catch { } }
        };

        try
        {
            if (!p.Start())
            {
                logWriter.Dispose();
                return new BrainOutcome.Failed(LocalizationCatalog.Format(Language, "Brain.CouldNotStart", cmd.Executable));
            }
            AttachKillOnCloseJobLocked(p);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            logWriter.Dispose();
            return new BrainOutcome.Failed(LocalizationCatalog.Format(Language, "Brain.CouldNotStartWithError", cmd.Executable, ex.Message));
        }

        _process = p;
        Spec = providerSpec;

        var deadline = DateTime.UtcNow + StartTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (IsListening(host, port))
            {
                return new BrainOutcome.Started();
            }
            if (p.HasExited)
            {
                break;
            }
            Thread.Sleep(200);
        }

        var tail = ReadLogTail();
        StopLocked();
        return new BrainOutcome.Failed(BrainLaunch.ExplainLogTail(tail, port, Language));
    }

    private void AttachKillOnCloseJobLocked(Process p)
    {
        try
        {
            if (_jobHandle != 0)
            {
                NativeMethods.CloseHandle(_jobHandle);
                _jobHandle = 0;
            }
            var job = NativeMethods.CreateJobObjectW(0, null);
            if (job == 0) return;

            var info = new NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                BasicLimitInformation = new NativeMethods.JOBOBJECT_BASIC_LIMIT_INFORMATION
                {
                    LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
                },
            };
            var size = (uint)Marshal.SizeOf<NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
            if (!NativeMethods.SetInformationJobObject(job, NativeMethods.JobObjectExtendedLimitInformation, ref info, size)
                || !NativeMethods.AssignProcessToJobObject(job, p.Handle))
            {
                NativeMethods.CloseHandle(job);
                return;
            }
            _jobHandle = job;
        }
        catch
        {
            // Fail-soft: older/nested job restriction should not prevent launching
        }
    }

    private string ReadLogTail(int maxBytes = 4000)
    {
        try
        {
            if (!File.Exists(LogPath)) return "";
            using var fs = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var len = fs.Length;
            var take = (int)Math.Min(maxBytes, len);
            fs.Seek(len - take, SeekOrigin.Begin);
            var buf = new byte[take];
            var read = fs.Read(buf, 0, take);
            return System.Text.Encoding.UTF8.GetString(buf, 0, read);
        }
        catch
        {
            return "";
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopLocked();
        }
    }

    private void StopLocked()
    {
        if (_process is { } p)
        {
            try
            {
                if (!p.HasExited)
                {
                    p.Kill(entireProcessTree: true);
                    p.WaitForExit(3000);
                }
            }
            catch { }
            p.Dispose();
            _process = null;
        }
        if (_jobHandle != 0)
        {
            try { NativeMethods.CloseHandle(_jobHandle); } catch { }
            _jobHandle = 0;
        }
        Spec = null;
    }

    public void Dispose() => Stop();
}
