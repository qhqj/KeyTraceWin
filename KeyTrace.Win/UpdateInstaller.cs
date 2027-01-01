using System.Diagnostics;
using System.Globalization;

namespace KeyTrace.Win;

// Stage beside the installed executable. The verified new copy can wait for the old image
// to unload before changing any installed file, including on Windows with file locking.
internal sealed class UpdateInstaller
{
    private const string AppFile = "KeyTrace.exe";
    private readonly string home;
    private readonly Guid id;
    private string Signal(string name) => $@"Local\KeyTraceWin.Update.{id:N}.{name}";
    internal string Stage => Path.Combine(home, $".KeyTrace-update-{id:N}");
    internal string Target => Path.Combine(home, AppFile);
    private string Incoming => Path.Combine(Stage, AppFile);
    private string Backup(string name) => Path.Combine(Stage, name + ".previous");
    private string Replacement => Path.Combine(Stage, "verified.tmp");
    private UpdateInstaller(string home, Guid id) { this.home = home; this.id = id; }

    internal static Version? InstalledVersion(string exe)
    {
        if (!File.Exists(exe) || !Path.GetFileName(exe).Equals(AppFile, StringComparison.OrdinalIgnoreCase)) return null;
        var info = FileVersionInfo.GetVersionInfo(exe);
        return info is { ProductName: "KeyTrace · 键迹", OriginalFilename: "KeyTrace.dll" }
            ? new(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) : null;
    }

    internal static UpdateInstaller Create(string home)
    {
        var install = new UpdateInstaller(Path.GetFullPath(home), Guid.NewGuid());
        if (Directory.Exists(install.Stage)) throw new IOException("Staging directory exists.");
        Directory.CreateDirectory(install.Stage);
        return install;
    }

    internal static Process Run(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException("Could not start KeyTrace.");
    }

    internal void HandOff(WindowsRelease release, Action flush, int? residentId = null)
    {
        if (release.Version <= ReleaseChannel.Current || InstalledVersion(Incoming) != release.Version ||
            InstalledVersion(Target) != ReleaseChannel.Current || !string.Equals(Target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("KeyTrace version or location");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, Signal("ready"));
        using var commit = new EventWaitHandle(false, EventResetMode.ManualReset, Signal("commit"));
        using var helper = Run(Incoming, "--finish-update", id.ToString("N"), (residentId ?? Environment.ProcessId).ToString(CultureInfo.InvariantCulture));
        var clock = Stopwatch.StartNew();
        while (!ready.WaitOne(100))
            if (helper.HasExited || clock.Elapsed.TotalSeconds > 20) throw new IOException("Update preflight failed.");
        flush();
        if (helper.HasExited || !commit.Set()) throw new IOException("Update cancelled.");
    }

    internal static bool Finish(string nonce, string processId)
    {
        if (!Guid.TryParseExact(nonce, "N", out var id) || !int.TryParse(processId, out var pid)) return false;
        var parent = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        if (parent == null) return false;
        var install = new UpdateInstaller(parent.FullName, id);
        if (!string.Equals(install.Incoming, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return false;
        using var old = Process.GetProcessById(pid);
        if (!string.Equals(old.MainModule?.FileName, install.Target, StringComparison.OrdinalIgnoreCase) ||
            InstalledVersion(install.Target) is not Version current || current >= ReleaseChannel.Current) return false;
        using var ready = EventWaitHandle.OpenExisting(install.Signal("ready"));
        using var commit = EventWaitHandle.OpenExisting(install.Signal("commit"));
        var english = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh";
        File.Copy(install.Incoming, install.Replacement);
        ready.Set();
        if (!commit.WaitOne(30000)) return false;
        if (!old.WaitForExit(60000))
            throw new IOException(english ? "KeyTrace is still running. Update cancelled." : "键迹仍在运行，更新已取消。");
        try
        {
            if (InstalledVersion(install.Target) != current) throw new IOException("KeyTrace changed during update.");
            install.ReplaceFiles(exe =>
            {
                using var check = Run(exe, "--check");
                if (!check.WaitForExit(30000) || check.ExitCode != 0) throw new IOException("KeyTrace self-check failed.");
                using var started = Run(exe, "--updated", nonce);
            });
        }
        catch
        {
            if (InstalledVersion(install.Target) == current)
            {
                using var previous = Run(install.Target);
            }
            throw;
        }
        return true;
    }

    internal void ReplaceFiles(Action<string> start)
    {
        var replaced = new Stack<string>();
        try
        {
            // Portable users sometimes copy only the EXE to a folder containing unrelated files.
            var readme = new FileInfo(Path.Combine(home, "Start here.txt"));
            bool package = readme is { Exists: true, Length: < 100000 } &&
                File.ReadAllText(readme.FullName).Contains("https://github.com/qhqj/KeyTraceWin", StringComparison.Ordinal);
            void Replace(string name, string source)
            {
                string target = Path.Combine(home, name);
                if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Link in application folder.");
                File.Replace(source, target, Backup(name));
                replaced.Push(name);
            }
            if (package)
                foreach (var name in ReleaseChannel.Contents.Where(n => n != AppFile))
                    if (File.Exists(Path.Combine(home, name))) Replace(name, Path.Combine(Stage, name));
            Replace(AppFile, Replacement);
            start(Target);
        }
        catch
        {
            List<Exception> errors = [];
            foreach (var name in replaced)
            {
                try { File.Replace(Backup(name), Path.Combine(home, name), null); }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 0) throw new IOException($"Recovery files: {Stage}", new AggregateException(errors));
            throw;
        }
    }

    internal void Clean()
    {
        // No recursive deletion or arbitrary paths. Only remove known files from this one attempt.
        if (!Directory.Exists(Stage) || File.GetAttributes(Stage).HasFlag(FileAttributes.ReparsePoint)) return;
        foreach (var name in ReleaseChannel.Contents)
        {
            File.Delete(Path.Combine(Stage, name));
            File.Delete(Backup(name));
        }
        File.Delete(Replacement);
        Directory.Delete(Stage, false);
    }

    internal static async Task CleanAfterRestart(string nonce)
    {
        if (!Guid.TryParseExact(nonce, "N", out var id)) return;
        var install = new UpdateInstaller(AppContext.BaseDirectory, id);
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(400).ConfigureAwait(false);
            try { install.Clean(); return; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { return; }
        }
    }
}
