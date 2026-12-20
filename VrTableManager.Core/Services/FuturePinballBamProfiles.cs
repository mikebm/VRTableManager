using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VrTableManager.Services;

/// <summary>Installs TerryRed's BAM profiles and PinEvent defaults from a user-provided Essentials folder.</summary>
public static class FuturePinballBamProfiles
{
    const string SettingsRelativePath =
        @"Setup and Guides\1 - Future Pinball and BAM - Install Guide\2 - BAM settings";
    const string PinEventSettingsFile = @"Scripts\PinEvent_V2_Settings.txt";

    static readonly string[] DesktopFiles =
    [
        @"BAM settings for desktop\bam.cfg",
        @"BAM settings for desktop\default.cfg",
        @"BAM settings for desktop\Reality.dat",
        @"BAM settings for desktop\plugins\iCom.cfg",
    ];

    static readonly string[] VrFiles =
    [
        @"BAM settings for VR\bam.cfg",
        @"BAM settings for VR\default.cfg",
        @"BAM settings for VR\Reality.dat",
        @"BAM settings for VR\plugins\iCom.cfg",
        @"BAM settings for VR\plugins\OpenVR.cfg",
    ];

    public static bool HasBackup(string fpDir) =>
        Directory.Exists(BackupDirectory(fpDir)) && !File.Exists(RestoredPath(fpDir));

    public static bool IsApplied(string fpDir)
    {
        var path = StatePath(fpDir);
        if (!File.Exists(path))
        {
            return false;
        }

        var state = ReadState(path);
        ValidateState(state, fpDir);

        return state.Files.Count == TargetFiles().Count
            && state.Files.All(file =>
            {
                var target = SafeTarget(fpDir, file.RelativePath);
                return File.Exists(target)
                    && HashFile(target).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);
            });
    }

    /// <summary>Finds an already-extracted Essentials package in Downloads, if present.</summary>
    public static string? FindExtractedAioFolder() =>
        FindExtractedAioFolder(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads"
            )
        );

    public static string? FindExtractedAioFolder(string downloads)
    {
        if (!Directory.Exists(downloads))
        {
            return null;
        }

        foreach (
            var candidate in Directory.EnumerateDirectories(
                downloads,
                "Future Pinball and BAM Essentials AIO*"
            )
        )
        {
            foreach (var root in new[] { Path.Combine(candidate, "FuturePinball"), candidate })
            {
                if (ContainsRequiredProfiles(root))
                {
                    return root;
                }
            }
        }

        return null;
    }

    /// <summary>Copies both profiles and resets only BAM-OpenVR's directly-contained cfg files.</summary>
    public static void Install(string fpDir, string extractedAioFolder)
    {
        EnsureWindows();
        if (
            string.IsNullOrWhiteSpace(fpDir)
            || !File.Exists(Path.Combine(fpDir, "Future Pinball.exe"))
            || !File.Exists(FpSetup.LoaderPath(new AppSettings { FpDir = fpDir }))
            || !File.Exists(FpSetup.LoaderPath(new AppSettings { FpDir = fpDir }, vr: true))
        )
        {
            throw new InvalidOperationException(
                "Choose a Future Pinball folder with both BAM\\FPLoader.exe and BAM-OpenVR\\FPLoader.exe installed."
            );
        }

        var sourceRoot = FindAioRoot(extractedAioFolder);
        var settingsRoot = Path.Combine(sourceRoot, SettingsRelativePath);
        var profileSources = DesktopFiles
            .Select(path => (Source: SourcePath(settingsRoot, path), Target: DesktopTarget(path)))
            .Concat(
                VrFiles.Select(path =>
                    (Source: SourcePath(settingsRoot, path), Target: VrTarget(path))
                )
            )
            .Append(
                (
                    Source: Path.Combine(sourceRoot, PinEventSettingsFile),
                    Target: PinEventSettingsFile
                )
            )
            .ToList();
        foreach (var (source, _) in profileSources)
        {
            if (!File.Exists(source))
            {
                throw new InvalidDataException(
                    $"The extracted Essentials folder is missing a required Future Pinball setup file: {source}"
                );
            }
        }

        var fullFpDir = Path.GetFullPath(fpDir);
        var backupDirectory = BackupDirectory(fullFpDir);
        var statePath = StatePath(fullFpDir);
        var fullStatePath = Path.GetFullPath(statePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullStatePath)!);
        using var gate =
            PlayStats.AcquireLock(fullStatePath + ".lock")
            ?? throw new IOException("Future Pinball BAM profiles are busy; try again.");

        EnsureOriginalBackup(fullFpDir, backupDirectory, profileSources.Select(p => p.Target));
        if (File.Exists(RestoredPath(fullFpDir)))
        {
            File.Delete(RestoredPath(fullFpDir));
        }

        foreach (var (source, targetRelativePath) in profileSources)
        {
            var target = SafeTarget(fullFpDir, targetRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }

        var cfgDirectory = Path.Combine(fullFpDir, "BAM-OpenVR", "cfg");
        if (Directory.Exists(cfgDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(cfgDirectory))
            {
                File.Delete(file);
            }
        }

        var state = new ProfileState
        {
            FuturePinballDir = fullFpDir,
            Files = profileSources
                .Select(p => new ProfileFile
                {
                    RelativePath = p.Target,
                    Sha256 = HashFile(SafeTarget(fullFpDir, p.Target)),
                })
                .ToList(),
        };
        SafeFile.WriteAllText(statePath, JsonSerializer.Serialize(state, JsonDefaults.Indented));
    }

    /// <summary>Restores files touched by Install, including any pre-existing BAM-OpenVR cfg files.</summary>
    public static bool RestoreOriginal(string fpDir)
    {
        EnsureWindows();
        var fullFpDir = Path.GetFullPath(fpDir);
        var backupDirectory = BackupDirectory(fullFpDir);
        var statePath = StatePath(fullFpDir);
        var fullStatePath = Path.GetFullPath(statePath);
        using var gate =
            PlayStats.AcquireLock(fullStatePath + ".lock")
            ?? throw new IOException("Future Pinball BAM profiles are busy; try again.");
        if (!Directory.Exists(backupDirectory))
        {
            return false;
        }

        var backup = ReadBackup(backupDirectory);
        ValidateBackup(backup);
        if (!PathEquals(backup.FuturePinballDir, fullFpDir))
        {
            throw new InvalidDataException(
                "The saved BAM profile backup belongs to a different Future Pinball folder."
            );
        }

        var profileTargets = TargetFiles();
        var cfgDirectory = Path.Combine(fullFpDir, "BAM-OpenVR", "cfg");
        if (Directory.Exists(cfgDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(cfgDirectory))
            {
                File.Delete(file);
            }
        }

        foreach (var target in profileTargets)
        {
            var relativePath = target;
            if (
                backup.Files.First(file =>
                    file.RelativePath.Equals(relativePath, StringComparison.OrdinalIgnoreCase)
                ) is
                { Existed: false }
            )
            {
                var path = SafeTarget(fullFpDir, relativePath);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        foreach (var file in backup.Files.Where(file => file.Existed))
        {
            var target = SafeTarget(fullFpDir, file.RelativePath);
            var saved = Path.Combine(backupDirectory, "files", file.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(saved, target, overwrite: true);
        }

        if (File.Exists(statePath))
        {
            File.Delete(statePath);
        }

        SafeFile.WriteAllText(
            RestoredPath(fullFpDir),
            DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)
        );
        return true;
    }

    static void EnsureOriginalBackup(
        string fpDir,
        string backupDirectory,
        IEnumerable<string> targetFiles
    )
    {
        if (Directory.Exists(backupDirectory))
        {
            ValidateBackup(ReadBackup(backupDirectory));
            return;
        }

        var temporaryDirectory = backupDirectory + ".tmp-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Path.Combine(temporaryDirectory, "files"));
        try
        {
            var files = new List<BackupFile>();
            foreach (var relativePath in targetFiles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                AddBackupFile(fpDir, temporaryDirectory, relativePath, files);
            }

            var cfgDirectory = Path.Combine(fpDir, "BAM-OpenVR", "cfg");
            if (Directory.Exists(cfgDirectory))
            {
                foreach (var path in Directory.EnumerateFiles(cfgDirectory))
                {
                    AddBackupFile(fpDir, temporaryDirectory, ToRelativePath(fpDir, path), files);
                }
            }

            var backup = new BackupState { FuturePinballDir = fpDir, Files = files };
            File.WriteAllText(
                Path.Combine(temporaryDirectory, "backup.json"),
                JsonSerializer.Serialize(backup, JsonDefaults.Indented)
            );
            Directory.Move(temporaryDirectory, backupDirectory);
        }
        catch
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            throw;
        }
    }

    static void AddBackupFile(
        string fpDir,
        string backupDirectory,
        string relativePath,
        List<BackupFile> files
    )
    {
        var target = SafeTarget(fpDir, relativePath);
        var existed = File.Exists(target);
        files.Add(new BackupFile { RelativePath = relativePath, Existed = existed });
        if (!existed)
        {
            return;
        }

        var saved = Path.Combine(backupDirectory, "files", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
        File.Copy(target, saved);
    }

    static List<string> TargetFiles() =>
        DesktopFiles
            .Select(DesktopTarget)
            .Concat(VrFiles.Select(VrTarget))
            .Append(PinEventSettingsFile)
            .ToList();

    static string DesktopTarget(string path) =>
        Path.Combine("BAM", path["BAM settings for desktop\\".Length..]);

    static string VrTarget(string path) =>
        Path.Combine("BAM-OpenVR", path["BAM settings for VR\\".Length..]);

    static string SourcePath(string settingsRoot, string path) => Path.Combine(settingsRoot, path);

    static string FindAioRoot(string extractedAioFolder)
    {
        if (string.IsNullOrWhiteSpace(extractedAioFolder))
        {
            throw new InvalidOperationException(
                "Choose the extracted Future Pinball Essentials folder."
            );
        }

        var root = Path.GetFullPath(extractedAioFolder);
        var candidates = new[] { root, Path.Combine(root, "FuturePinball") };
        var source = candidates.FirstOrDefault(ContainsRequiredProfiles);
        return source
            ?? throw new InvalidDataException(
                "That folder doesn't contain TerryRed's desktop and VR BAM settings and PinEvent defaults. Choose the extracted FuturePinball folder or its AIO parent folder."
            );
    }

    static bool ContainsRequiredProfiles(string root)
    {
        var settings = Path.Combine(root, SettingsRelativePath);
        return DesktopFiles.Concat(VrFiles).All(file => File.Exists(Path.Combine(settings, file)))
            && File.Exists(Path.Combine(root, PinEventSettingsFile));
    }

    static string BackupDirectory(string fpDir) =>
        Path.Combine(
            AppSettings.DataDir,
            "FuturePinballBamProfiles",
            DirectoryKey(fpDir) + ".backup"
        );

    static string StatePath(string fpDir) =>
        Path.Combine(
            AppSettings.DataDir,
            "FuturePinballBamProfiles",
            DirectoryKey(fpDir) + ".json"
        );

    static string RestoredPath(string fpDir) =>
        Path.Combine(
            AppSettings.DataDir,
            "FuturePinballBamProfiles",
            DirectoryKey(fpDir) + ".restored"
        );

    static string DirectoryKey(string fpDir)
    {
        var normalized = Path.GetFullPath(fpDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(normalized.ToUpperInvariant()))
        );
    }

    static string ToRelativePath(string root, string path) =>
        Path.GetRelativePath(Path.GetFullPath(root), path);

    static string SafeTarget(string fpDir, string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            throw new InvalidDataException(
                "A BAM profile path must be relative to the Future Pinball folder."
            );
        }

        var root =
            Path.GetFullPath(fpDir).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(root, relativePath));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "A BAM profile path points outside the Future Pinball folder."
            );
        }

        return target;
    }

    static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static BackupState ReadBackup(string directory)
    {
        try
        {
            return JsonSerializer.Deserialize<BackupState>(
                    File.ReadAllText(Path.Combine(directory, "backup.json")),
                    JsonDefaults.Indented
                ) ?? throw new InvalidDataException("The saved BAM profile backup is empty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The saved BAM profile backup is invalid.", e);
        }
    }

    static void ValidateBackup(BackupState backup)
    {
        var targetFiles = TargetFiles().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (
            string.IsNullOrWhiteSpace(backup.FuturePinballDir)
            || backup.Files.Any(file =>
                string.IsNullOrWhiteSpace(file.RelativePath)
                || Path.IsPathRooted(file.RelativePath)
                || file.RelativePath.Split(
                        Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar
                    )
                    .Any(part => part == "..")
                || (
                    !targetFiles.Contains(file.RelativePath)
                    && !IsDirectOpenVrCfgFile(file.RelativePath)
                )
            )
            || targetFiles.Any(target =>
                !backup.Files.Any(file =>
                    file.RelativePath.Equals(target, StringComparison.OrdinalIgnoreCase)
                )
            )
            || backup
                .Files.Select(file => file.RelativePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count() != backup.Files.Count
            || backup
                .Files.Where(file => file.Existed)
                .Any(file =>
                    !File.Exists(
                        Path.Combine(
                            BackupDirectory(backup.FuturePinballDir),
                            "files",
                            file.RelativePath
                        )
                    )
                )
        )
        {
            throw new InvalidDataException(
                "The saved BAM profile backup is incomplete or invalid."
            );
        }
    }

    static bool IsDirectOpenVrCfgFile(string relativePath)
    {
        var parts = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Length == 3
            && parts[0].Equals("BAM-OpenVR", StringComparison.OrdinalIgnoreCase)
            && parts[1].Equals("cfg", StringComparison.OrdinalIgnoreCase);
    }

    static ProfileState ReadState(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<ProfileState>(
                    File.ReadAllText(path),
                    JsonDefaults.Indented
                ) ?? throw new InvalidDataException("The BAM profile state is empty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The BAM profile state is invalid.", e);
        }
    }

    static void ValidateState(ProfileState state, string fpDir)
    {
        var targetFiles = TargetFiles().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (
            !PathEquals(state.FuturePinballDir, fpDir)
            || state.Files.Count != targetFiles.Count
            || state.Files.Any(file =>
                !targetFiles.Contains(file.RelativePath)
                || file.Sha256.Length != 64
                || !file.Sha256.All(Uri.IsHexDigit)
            )
            || state
                .Files.Select(file => file.RelativePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count() != targetFiles.Count
        )
        {
            throw new InvalidDataException("The saved BAM profile state is incomplete or invalid.");
        }
    }

    static bool PathEquals(string left, string right) =>
        string.Equals(
            Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase
        );

    static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Future Pinball BAM settings are Windows-only."
            );
        }
    }

    sealed class ProfileState
    {
        public string FuturePinballDir { get; set; } = "";
        public List<ProfileFile> Files { get; set; } = [];
    }

    sealed class ProfileFile
    {
        public string RelativePath { get; set; } = "";
        public string Sha256 { get; set; } = "";
    }

    sealed class BackupState
    {
        public string FuturePinballDir { get; set; } = "";
        public List<BackupFile> Files { get; set; } = [];
    }

    sealed class BackupFile
    {
        public string RelativePath { get; set; } = "";
        public bool Existed { get; set; }
    }
}
