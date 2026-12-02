using System.Diagnostics;
using System.IO.Compression;
using VrTableManager.Models;
using VrTableManager.Services;

static class FpSetupChecks
{
    public static async Task<List<(bool, string)>> RunAsync(string root)
    {
        var results = new List<(bool, string)>();
        var dir = Path.Combine(root, "future-pinball");
        Directory.CreateDirectory(Path.Combine(dir, "BAM"));
        Directory.CreateDirectory(Path.Combine(dir, "BAM-OpenVR"));
        File.WriteAllText(Path.Combine(dir, "Future Pinball.exe"), "");
        File.WriteAllText(Path.Combine(dir, "BAM", "FPLoader.exe"), "");
        File.WriteAllText(Path.Combine(dir, "BAM-OpenVR", "FPLoader.exe"), "");

        var settings = new AppSettings { FpDir = dir, FpRunAsAdmin = false };
        var noDesktopBamDir = Path.Combine(root, "future-pinball-no-desktop-bam");
        Directory.CreateDirectory(noDesktopBamDir);
        File.WriteAllText(Path.Combine(noDesktopBamDir, "Future Pinball.exe"), "");
        var noDesktopBam = new AppSettings { FpDir = noDesktopBamDir };
        var desktopBamRejected = false;
        try
        {
            FuturePinballSetup.EnsureDesktopBam(noDesktopBam);
        }
        catch (InvalidOperationException e)
        {
            desktopBamRejected = e.Message.Contains("desktop BAM's FPLoader.exe is missing");
        }
        results.Add(
            (
                desktopBamRejected,
                "rejects a Future Pinball install without desktop BAM"
            )
        );
        try
        {
            FuturePinballSetup.EnsureDesktopBam(settings);
            results.Add((true, "accepts an installed desktop BAM loader"));
        }
        catch (InvalidOperationException)
        {
            results.Add((false, "accepts an installed desktop BAM loader"));
        }
        results.Add(
            (
                !new AppSettings().FpRunAsAdmin,
                "Future Pinball does not default to UAC elevation"
            )
        );

        var playerFiles = Path.Combine(root, "pinup-player-package", "PinUPSystem");
        Directory.CreateDirectory(playerFiles);
        File.WriteAllText(Path.Combine(playerFiles, "PinUpPlayer.exe"), "player");
        File.WriteAllText(Path.Combine(playerFiles, "PinUpPlayerRegister.bat"), "register");
        var installedPlayer = Path.Combine(root, "pinup-player-installed");
        Directory.CreateDirectory(Path.Combine(installedPlayer, "PUPVideos"));
        File.WriteAllText(
            Path.Combine(installedPlayer, "PUPVideos", "my-pack.txt"),
            "keep"
        );
        PinupPlayerSetup.InstallSystemFiles(playerFiles, installedPlayer);
        results.Add(
            (
                PinupPlayerSetup.IsInstalled(installedPlayer)
                    && File.ReadAllText(
                        Path.Combine(installedPlayer, "PUPVideos", "my-pack.txt")
                    ) == "keep"
                    && PinupPlayerSetup.FindInstalledSystemDir(
                        [Path.Combine(root, "missing-player"), installedPlayer]
                    ) == installedPlayer
                    && PinupPlayerSetup.FindSystemDir(
                        new AppSettings
                        {
                            FpPupVideosDir = Path.Combine(installedPlayer, "PUPVideos"),
                        }
                    ) == installedPlayer
                    && PinupPlayerSetup.SystemDirForVideos(
                        Path.Combine(installedPlayer, "PUPVideos")
                    ) == installedPlayer,
                "installs standalone PinUP Player files without replacing existing PUPVideos"
            )
        );
        var playerArchive = Path.Combine(root, "pinup-player-test.zip");
        using (var package = ZipFile.Open(playerArchive, ZipArchiveMode.Create))
        {
            Add(package, "PinUPSystem/PinUpPlayer.exe");
            Add(package, "PinUPSystem/PinUpPlayerRegister.bat");
            Add(package, "ReadME.txt");
        }
        results.Add(
            (
                PinupPlayerSetup.IsPlayerArchive(playerArchive),
                "recognizes the official standalone PinUP Player archive layout"
            )
        );

        results.Add(
            (
                FpSetup.HasFuturePinball(settings) && FpSetup.HasBamOpenVr(settings),
                "detects Future Pinball and its installed BAM-OpenVR loader"
            )
        );
        results.Add(
            (
                BamCheck.InstalledVersion(settings, vr: true) != null,
                "reports the installed BAM-OpenVR loader version"
            )
        );

        var desktopOnlyDir = Path.Combine(root, "future-pinball-desktop-only");
        Directory.CreateDirectory(Path.Combine(desktopOnlyDir, "BAM"));
        File.WriteAllText(Path.Combine(desktopOnlyDir, "Future Pinball.exe"), "");
        File.WriteAllText(Path.Combine(desktopOnlyDir, "BAM", "FPLoader.exe"), "");
        var desktopOnly = new AppSettings { FpDir = desktopOnlyDir };
        results.Add(
            (
                FpSetup.HasFuturePinball(desktopOnly)
                    && !FpSetup.HasBamOpenVr(desktopOnly)
                    && BamCheck.InstalledVersion(desktopOnly, vr: true) == null
                    && FpSetup.Describe(desktopOnly).Contains("Install BAM-OpenVR for VR play"),
                "detects installed Future Pinball with only BAM-OpenVR missing"
            )
        );

        var desktop = Launcher.FpStartInfo(settings, @"C:\Tables\Desktop Table.fpt", vr: false);
        var vr = Launcher.FpStartInfo(settings, @"C:\Tables\VR Table.fpt", vr: true);
        results.Add(
            (
                Engines.For(TableManifest.FuturePinball).SupportsDesktopMode
                    && desktop.FileName == Path.Combine(dir, "BAM", "FPLoader.exe")
                    && desktop.Arguments == "/open \"C:\\Tables\\Desktop Table.fpt\" /play /exit"
                    && !desktop.UseShellExecute
                    && vr.FileName == Path.Combine(dir, "BAM-OpenVR", "FPLoader.exe")
                    && vr.Arguments == "/open \"C:\\Tables\\VR Table.fpt\" /play /exit",
                "Future Pinball launches desktop BAM or BAM-OpenVR for the selected mode"
            )
        );

        var packagePath = Path.Combine(root, "bam-openvr-test.zip");
        using (var package = ZipFile.Open(packagePath, ZipArchiveMode.Create))
        {
            Add(package, "BAM-OpenVR/FPLoader.exe");
            Add(package, "BAM-OpenVR/plugins/OpenVR.dll");
            Add(package, "BAM-OpenVR/plugins/openvr_api.dll");
        }
        results.Add(
            (
                FuturePinballSetup.IsOpenVrArchive(packagePath),
                "BAM-OpenVR package validation requires its loader and OpenVR runtime"
            )
        );

        FuturePinballSetup.InstallOpenVrArchive(settings, packagePath);
        results.Add(
            (
                File.Exists(FpSetup.LoaderPath(settings))
                    && File.Exists(FpSetup.LoaderPath(settings, vr: true))
                    && FpSetup.Describe(settings).Contains("BAM desktop and BAM-OpenVR ready"),
                "installing BAM-OpenVR keeps desktop BAM side by side"
            )
        );

        settings.FpRunAsAdmin = true;
        var elevated = Launcher.FpStartInfo(settings, @"C:\Tables\Table.fpt", vr: true);
        results.Add(
            (
                elevated.UseShellExecute
                    && elevated.Verb == "runas"
                    && elevated.FileName == Path.Combine(dir, "BAM-OpenVR", "FPLoader.exe"),
                "the administrator option applies to the selected BAM loader"
            )
        );

        if (OperatingSystem.IsWindows())
        {
            using var installer = Process.Start(
                new ProcessStartInfo("cmd.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    ArgumentList = { "/c", "ping -n 20 127.0.0.1 > nul" },
                }
            )!;
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            var cancelled = false;
            try
            {
                await FuturePinballSetup.WaitForInstallerAsync(installer, cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                cancelled = true;
            }
            results.Add(
                (
                    cancelled && installer.HasExited,
                    "cancelling an active installer terminates it before returning"
                )
            );
        }

        return results;
    }

    static void Add(ZipArchive package, string entryName)
    {
        using var entry = package.CreateEntry(entryName).Open();
        entry.WriteByte(0);
    }
}
