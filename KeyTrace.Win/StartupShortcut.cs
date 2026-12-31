using System.Runtime.InteropServices;

namespace KeyTrace.Win;

// Current-user Startup shortcut. Only invoked by an explicit control in the app.
internal static class StartupShortcut
{
    public static string Location => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        "KeyTrace for Windows.lnk");
    public static bool Exists => File.Exists(Location);
    internal static void Set(string path, bool enabled, string executable)
    {
        if (!enabled && !File.Exists(path)) return;
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        try
        {
            object link = ((dynamic)shell).CreateShortcut(path);
            try
            {
                dynamic shortcut = link;
                if (File.Exists(path) && (string)shortcut.Description != "KeyTrace for Windows")
                    throw new IOException("Another shortcut already uses " + path);
                if (!enabled) { File.Delete(path); return; }
                shortcut.TargetPath = executable;
                shortcut.Arguments = "--login";
                shortcut.Description = "KeyTrace for Windows";
                shortcut.WorkingDirectory = Path.GetDirectoryName(executable)!;
                shortcut.Save();
                if (!File.Exists(path)) throw new IOException("Could not create " + path);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
    public static void Enable(bool enabled) => Set(Location, enabled, Environment.ProcessPath!);
}
