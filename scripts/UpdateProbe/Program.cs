namespace KeyTrace.Win;

// Test-only entry point. This executable has no WPF, storage, input or startup code.
// Build two versions with the production installer to exercise the real Windows handoff.
internal static class App
{
    private static int Main(string[] args)
    {
        try
        {
            var home = AppContext.BaseDirectory;
            if (args is ["--finish-update", var nonce, var pid])
                return UpdateInstaller.Finish(nonce, pid) ? 0 : 1;
            if (!File.Exists(Path.Combine(home, "probe.marker"))) return 2;
            if (args is ["--check"]) return File.Exists(Path.Combine(home, "reject.marker")) ? 3 : 0;
            if (args is ["--updated", var job])
            {
                UpdateInstaller.CleanAfterRestart(job).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(home, "restarted.marker"), ReleaseChannel.Current.ToString());
                return 0;
            }
            if (args.Length == 0)
            {
                File.WriteAllText(Path.Combine(home, "recovered.marker"), ReleaseChannel.Current.ToString());
                return 0;
            }
            if (args is not ["--begin"]) return 4;
            var stage = UpdateInstaller.Create(home);
            string source = Path.Combine(home, "candidate", "KeyTrace.exe");
            File.Copy(source, Path.Combine(stage.Stage, "KeyTrace.exe"));
            stage.HandOff(new WindowsRelease(UpdateInstaller.InstalledVersion(source)!, 1, ""),
                () => File.WriteAllText(Path.Combine(home, "saved.marker"), ReleaseChannel.Current.ToString()));
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "probe-error.txt"), e.ToString());
            return 5;
        }
    }
}
