using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;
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

        if (OperatingSystem.IsWindows())
        {
            var oldDataDir = Environment.GetEnvironmentVariable("VRTM_DATA_DIR");
            var profileDataDir = Path.Combine(root, "future-pinball-profile-data");
            Environment.SetEnvironmentVariable("VRTM_DATA_DIR", profileDataDir);
            var profileFpDir = Path.Combine(root, "future-pinball-profile-target");
            var downloadsDir = Path.Combine(root, "Downloads");
            var sourceRoot = Path.Combine(
                downloadsDir,
                "Future Pinball and BAM Essentials AIO - 3.7",
                "FuturePinball"
            );
            var settingsRoot = Path.Combine(
                sourceRoot,
                "Setup and Guides",
                "1 - Future Pinball and BAM - Install Guide",
                "2 - BAM settings"
            );
            Directory.CreateDirectory(Path.Combine(profileFpDir, "BAM", "plugins"));
            Directory.CreateDirectory(Path.Combine(profileFpDir, "BAM-OpenVR", "plugins"));
            Directory.CreateDirectory(Path.Combine(profileFpDir, "BAM-OpenVR", "cfg", "keep-folder"));
            File.WriteAllText(Path.Combine(profileFpDir, "Future Pinball.exe"), "");
            File.WriteAllText(Path.Combine(profileFpDir, "BAM", "FPLoader.exe"), "");
            File.WriteAllText(Path.Combine(profileFpDir, "BAM-OpenVR", "FPLoader.exe"), "");
            File.WriteAllText(Path.Combine(profileFpDir, "BAM", "bam.cfg"), "original desktop");
            File.WriteAllText(
                Path.Combine(profileFpDir, "BAM-OpenVR", "plugins", "OpenVR.cfg"),
                "original VR"
            );
            File.WriteAllText(
                Path.Combine(profileFpDir, "BAM-OpenVR", "cfg", "generated.cfg"),
                "generated"
            );
            File.WriteAllText(
                Path.Combine(profileFpDir, "BAM-OpenVR", "cfg", "keep-folder", "keep.txt"),
                "keep"
            );
            Directory.CreateDirectory(Path.Combine(profileFpDir, "Scripts"));
            File.WriteAllText(
                Path.Combine(profileFpDir, "Scripts", "PinEvent_V2_Settings.txt"),
                "original PinEvent settings"
            );

            var profileFiles = new[]
            {
                (@"BAM settings for desktop\bam.cfg", @"BAM\bam.cfg", "desktop bam"),
                (@"BAM settings for desktop\default.cfg", @"BAM\default.cfg", "desktop default"),
                (@"BAM settings for desktop\Reality.dat", @"BAM\Reality.dat", "desktop reality"),
                (
                    @"BAM settings for desktop\plugins\iCom.cfg",
                    @"BAM\plugins\iCom.cfg",
                    "desktop icom"
                ),
                (@"BAM settings for VR\bam.cfg", @"BAM-OpenVR\bam.cfg", "vr bam"),
                (@"BAM settings for VR\default.cfg", @"BAM-OpenVR\default.cfg", "vr default"),
                (@"BAM settings for VR\Reality.dat", @"BAM-OpenVR\Reality.dat", "vr reality"),
                (
                    @"BAM settings for VR\plugins\iCom.cfg",
                    @"BAM-OpenVR\plugins\iCom.cfg",
                    "vr icom"
                ),
                (
                    @"BAM settings for VR\plugins\OpenVR.cfg",
                    @"BAM-OpenVR\plugins\OpenVR.cfg",
                    "vr openvr"
                ),
            };
            foreach (var (sourceRelativePath, _, contents) in profileFiles)
            {
                var source = Path.Combine(settingsRoot, sourceRelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(source)!);
                File.WriteAllText(source, contents);
            }
            Directory.CreateDirectory(Path.Combine(sourceRoot, "Scripts"));
            File.WriteAllText(
                Path.Combine(sourceRoot, "Scripts", "PinEvent_V2_Settings.txt"),
                "TerryRed PinEvent defaults"
            );

            try
            {
                FuturePinballBamProfiles.Install(profileFpDir, sourceRoot);
                var installed =
                    FuturePinballBamProfiles.FindExtractedAioFolder(downloadsDir) == sourceRoot
                    && FuturePinballBamProfiles.IsApplied(profileFpDir)
                    && profileFiles.All(profile =>
                        File.ReadAllText(Path.Combine(profileFpDir, profile.Item2)) == profile.Item3
                    )
                    && File.ReadAllText(
                        Path.Combine(profileFpDir, "Scripts", "PinEvent_V2_Settings.txt")
                    ) == "TerryRed PinEvent defaults"
                    && !File.Exists(
                        Path.Combine(profileFpDir, "BAM-OpenVR", "cfg", "generated.cfg")
                    )
                    && File.Exists(
                        Path.Combine(profileFpDir, "BAM-OpenVR", "cfg", "keep-folder", "keep.txt")
                    )
                    && FuturePinballBamProfiles.HasBackup(profileFpDir);
                var restored = FuturePinballBamProfiles.RestoreOriginal(profileFpDir);
                results.Add(
                    (
                        installed
                            && restored
                            && !FuturePinballBamProfiles.IsApplied(profileFpDir)
                            && !FuturePinballBamProfiles.HasBackup(profileFpDir)
                            && File.ReadAllText(Path.Combine(profileFpDir, "BAM", "bam.cfg"))
                                == "original desktop"
                            && File.ReadAllText(
                                    Path.Combine(profileFpDir, "BAM-OpenVR", "plugins", "OpenVR.cfg")
                                ) == "original VR"
                            && File.ReadAllText(
                                    Path.Combine(profileFpDir, "BAM-OpenVR", "cfg", "generated.cfg")
                                ) == "generated"
                            && File.ReadAllText(
                                    Path.Combine(profileFpDir, "Scripts", "PinEvent_V2_Settings.txt")
                                ) == "original PinEvent settings"
                            && !File.Exists(
                                Path.Combine(profileFpDir, "BAM", "default.cfg")
                            ),
                        "installs desktop/VR BAM profiles and PinEvent defaults, then restores overwritten, removed, and new files"
                    )
                );
            }
            finally
            {
                Environment.SetEnvironmentVariable("VRTM_DATA_DIR", oldDataDir);
            }
        }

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

        if (OperatingSystem.IsWindows())
        {
            var profileKey = $@"Software\VrTableManager\SmokeTest\{Guid.NewGuid():N}";
            var gamePlayerKey = profileKey + @"\GamePlayer";
            var editorKey = profileKey + @"\Editor";
            var backupPath = Path.Combine(root, "future-pinball-profile-backup.json");
            try
            {
                using (
                    var gamePlayer = Registry.CurrentUser.CreateSubKey(gamePlayerKey)
                        ?? throw new InvalidOperationException("Couldn't create the test registry key.")
                )
                {
                    gamePlayer.SetValue("VerticalSync", 7, RegistryValueKind.DWord);
                    gamePlayer.SetValue("Width", 1600, RegistryValueKind.DWord);
                    gamePlayer.SetValue("RotateDegrees", 3, RegistryValueKind.DWord);
                }
                using (
                    var editor = Registry.CurrentUser.CreateSubKey(editorKey)
                        ?? throw new InvalidOperationException("Couldn't create the test registry key.")
                )
                {
                    editor.SetValue("LoadImagesIntoEditor", 1, RegistryValueKind.DWord);
                }

                var backedUp = FuturePinballProfile.ApplyTo(
                    true,
                    backupPath,
                    gamePlayerKey,
                    editorKey
                );
                using var vrSettings = Registry.CurrentUser.OpenSubKey(gamePlayerKey);
                using var vrEditor = Registry.CurrentUser.OpenSubKey(editorKey);
                var vrProfileApplied =
                    backedUp
                    && (int)vrSettings!.GetValue("VerticalSync")! == 0
                    && (int)vrSettings.GetValue("RotateDegrees")! == 0
                    && (int)vrSettings.GetValue("PlayfieldReflections")! == 0
                    && (int)vrSettings.GetValue("Width")! == 1600
                    && (int)vrEditor!.GetValue("LoadImagesIntoEditor")! == 0;
                var secondBackup = FuturePinballProfile.ApplyTo(
                    false,
                    backupPath,
                    gamePlayerKey,
                    editorKey
                );
                using var desktopSettings = Registry.CurrentUser.OpenSubKey(gamePlayerKey);
                var desktopProfileApplied =
                    !secondBackup
                    && (int)desktopSettings!.GetValue("VerticalSync")! == 1
                    && (int)desktopSettings.GetValue("RotateDegrees")! == 0
                    && (int)desktopSettings.GetValue("PlayfieldReflections")! == 1
                    && (int)desktopSettings.GetValue("Width")! == 1600;
                var restored = FuturePinballProfile.RestoreOriginal(
                    backupPath,
                    gamePlayerKey,
                    editorKey
                );
                using var restoredSettings = Registry.CurrentUser.OpenSubKey(gamePlayerKey);
                using var restoredEditor = Registry.CurrentUser.OpenSubKey(editorKey);
                results.Add(
                    (
                        vrProfileApplied
                            && desktopProfileApplied
                            && restored
                            && (int)restoredSettings!.GetValue("VerticalSync")! == 7
                            && (int)restoredSettings.GetValue("RotateDegrees")! == 3
                            && (int)restoredSettings.GetValue("Width")! == 1600
                            && !restoredSettings.GetValueNames().Contains("PlayfieldReflections")
                            && (int)restoredEditor!.GetValue("LoadImagesIntoEditor")! == 1,
                        "applies desktop/VR settings, preserves display settings, and restores the original registry values"
                    )
                );
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(profileKey, throwOnMissingSubKey: false);
                if (File.Exists(backupPath))
                {
                    File.Delete(backupPath);
                }
            }
        }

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
