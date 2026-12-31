using System.IO.Compression;
using System.Security.Cryptography;
using KeyTrace.Win;

internal static partial class Program
{
    private static void TestUpdates(string folder)
    {
        static byte[] Package(string first = "KeyTrace.exe")
        {
            using var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            {
                foreach (var name in ReleaseChannel.Contents)
                {
                    var entry = zip.CreateEntry(name == "KeyTrace.exe" ? first : name);
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write("new " + name);
                }
            }
            return bytes.ToArray();
        }
        byte[] archive = Package();
        var model = new WindowsRelease(new Version(2, 1, 2), archive.Length, Convert.ToHexString(SHA256.HashData(archive)));
        const string origin = "https://github.com/qhqj/KeyTraceWin/releases/download/v2.1.2/SHA256SUMS";
        string line = model.Digest + "  " + model.FileName + "\r\n";
        Check(ReleaseChannel.StableVersion(new Uri(origin)) == model.Version, "stable tag");
        Check(ReleaseChannel.ReadChecksum(model.Version, archive.Length, line) == model, "Windows x64 checksum");
        Reject(() => ReleaseChannel.StableVersion(new Uri(origin.Replace("github.com", "other.example"))), "untrusted release URL");
        Reject(() => ReleaseChannel.StableVersion(new Uri(origin.Replace("v2.1.2", "v2.1.2-rc1"))), "unstable version");
        Reject(() => ReleaseChannel.StableVersion(new Uri(origin.Replace("qhqj", "other"))), "other repository");
        Reject(() => ReleaseChannel.ReadChecksum(model.Version, 0, line), "empty package");
        Reject(() => ReleaseChannel.ReadChecksum(model.Version, 9999999999, line), "oversized package");
        Reject(() => ReleaseChannel.ReadChecksum(model.Version, 100, line[1..]), "bad digest");
        Reject(() => ReleaseChannel.ReadChecksum(model.Version, 100, line.Replace("win-x64", "win-arm64")), "wrong CPU");
        Check(ReleaseChannel.SafeRedirect(new Uri("https://release-assets.githubusercontent.com/a")) &&
            !ReleaseChannel.SafeRedirect(new Uri("http://release-assets.githubusercontent.com/a")) &&
            !ReleaseChannel.SafeRedirect(new Uri("https://release-assets.githubusercontent.com.example/a")) &&
            !ReleaseChannel.SafeRedirect(new Uri("https://example.net@objects.githubusercontent.com/a")) &&
            !ReleaseChannel.SafeRedirect(new Uri("/file", UriKind.Relative)), "asset CDN redirects");

        var home = Directory.CreateDirectory(Path.Combine(folder, "KeyTrace portable 测试")).FullName;
        var setup = UpdateInstaller.Create(home);
        void Extract(byte[] bytes, WindowsRelease release, CancellationToken token = default) =>
            ReleaseChannel.VerifyAndExtractAsync(release, new MemoryStream(bytes), setup.Stage, null, token).GetAwaiter().GetResult();
        Reject(() => Extract(archive[..^1], model), "truncated download");
        Reject(() => Extract(archive, model with { Size = model.Size - 1 }), "long download");
        Reject(() => Extract(archive, model with { Digest = new string('0', 64) }), "hash mismatch");
        foreach (var bad in new[] { "../KeyTrace.exe", "PRIVACY.md", "unrelated.exe" })
        {
            byte[] altered = Package(bad);
            Reject(() => Extract(altered, model with { Size = altered.Length, Digest = Convert.ToHexString(SHA256.HashData(altered)) }),
                "ZIP path or duplicate " + bad);
        }
        bool cancelled = false;
        try { Extract(archive, model, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && !Directory.EnumerateFiles(setup.Stage).Any(), "cancel and rejection leave no payload");
        File.WriteAllText(setup.Target, "old program");
        const string original = "https://github.com/qhqj/KeyTraceWin";
        var readme = Path.Combine(home, "Start here.txt");
        var userFile = Path.Combine(home, "users-notes.txt");
        File.WriteAllText(readme, original);
        File.WriteAllText(userFile, "keep me");
        void Prepare()
        {
            Extract(archive, model);
            File.Copy(Path.Combine(setup.Stage, "KeyTrace.exe"), Path.Combine(setup.Stage, "verified.tmp"));
        }
        Prepare();
        bool rejected = false;
        try { setup.ReplaceFiles(_ => throw new InvalidDataException("failed self-check")); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected && File.ReadAllText(setup.Target) == "old program" && File.ReadAllText(readme) == original,
            "failed self-check rolls back all published files");
        setup.Clean();
        setup = UpdateInstaller.Create(home);
        Prepare();
        var target = setup.Target;
        setup.ReplaceFiles(path => Check(target == path && File.ReadAllText(path) == "new KeyTrace.exe", "launch from same location"));
        setup.Clean();
        Check(File.ReadAllText(readme) == "new Start here.txt" && !Directory.Exists(setup.Stage) &&
            File.ReadAllText(userFile) == "keep me", "only known files change");
    }
}
