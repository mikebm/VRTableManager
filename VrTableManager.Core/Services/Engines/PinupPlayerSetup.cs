using System.Diagnostics;
using System.IO.Compression;

namespace VrTableManager.Services;

/// <summary>Installs the official standalone PinUP Player package without installing PinUP Popper.</summary>
public static class PinupPlayerSetup
{
    const string ArchiveUrl = "https://www.nailbuster.com/updatesv15/PinUPPlayer_v150_2025.zip";
    const string SystemFolderName = "PinUPSystem";

    public static string DefaultSystemDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "VPinball",
            SystemFolderName
        );

    public static string PupVideosDir(string systemDir) => Path.Combine(systemDir, "PUPVideos");

    public static string? FindSystemDir(AppSettings settings)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.FpPupVideosDir))
        {
            try
            {
                var videosDir = Path.GetFullPath(settings.FpPupVideosDir);
                var parent = Path.GetDirectoryName(videosDir);
                if (
                    string.Equals(
                        Path.GetFileName(videosDir),
                        "PUPVideos",
                        StringComparison.OrdinalIgnoreCase
                    )
                    && parent != null
                )
                {
                    candidates.Add(parent);
                }
            }
            catch (ArgumentException) { }
        }

        if (!string.IsNullOrWhiteSpace(settings.FpDir))
        {
            var fpParent = Path.GetDirectoryName(
                settings.FpDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            );
            if (!string.IsNullOrWhiteSpace(fpParent))
            {
                candidates.Add(Path.Combine(fpParent, SystemFolderName));
            }
        }

        candidates.Add(DefaultSystemDir);
        candidates.Add(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                SystemFolderName
            )
        );
        if (OperatingSystem.IsWindows())
        {
            candidates.Add(@"C:\PinUPSystem");
            candidates.Add(@"C:\vPinball\PinUPSystem");
        }

        return FindInstalledSystemDir(candidates);
    }

    public static string? FindInstalledSystemDir(IEnumerable<string> candidates) =>
        candidates.FirstOrDefault(IsInstalled);

    public static bool IsInstalled(string systemDir) =>
        !string.IsNullOrWhiteSpace(systemDir)
        && File.Exists(Path.Combine(systemDir, "PinUpPlayer.exe"));

    public static string SystemDirForVideos(string? videosDir)
    {
        if (string.IsNullOrWhiteSpace(videosDir))
        {
            return DefaultSystemDir;
        }

        var fullVideosDir = Path.GetFullPath(videosDir);
        var systemDir = Path.GetDirectoryName(fullVideosDir);
        if (
            !string.Equals(
                Path.GetFileName(fullVideosDir),
                "PUPVideos",
                StringComparison.OrdinalIgnoreCase
            )
            || systemDir == null
        )
        {
            throw new InvalidOperationException(
                "Choose the PinUPSystem PUPVideos folder before installing PinUP Player."
            );
        }

        return systemDir;
    }

    public static string Describe(AppSettings settings)
    {
        var installedDir = FindSystemDir(settings);
        return installedDir is { } dir
            ? $"PinUP Player found in {dir}. Future Pinball PuP packs use its PUPVideos folder."
            : "PinUP Player not found. Future Pinball PuP packs need PinUP Player, but not the Popper front-end.";
    }

    public static async Task InstallAsync(
        string systemDir,
        IProgress<double>? progress,
        Action<string>? status,
        CancellationToken ct
    )
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("PinUP Player is Windows-only.");
        }

        var fullSystemDir = Path.GetFullPath(systemDir);
        EnsureInstallLocation(fullSystemDir);
        if (IsInstalled(fullSystemDir))
        {
            throw new InvalidOperationException(
                $"PinUP Player is already present in {fullSystemDir}. Choose that installation's PUPVideos folder instead."
            );
        }

        var archivePath = Path.Combine(Path.GetTempPath(), $"PinUPPlayer-{Guid.NewGuid():N}.zip");
        var stagingDir = Path.Combine(Path.GetTempPath(), $"PinUPPlayer-{Guid.NewGuid():N}");
        try
        {
            status?.Invoke("Downloading the official PinUP Player-only package…");
            await Http.DownloadFileAsync(ArchiveUrl, archivePath, progress, ct);
            ct.ThrowIfCancellationRequested();
            if (!IsPlayerArchive(archivePath))
            {
                throw new InvalidDataException(
                    "The downloaded file isn't the official PinUP Player-only package."
                );
            }

            status?.Invoke("Extracting PinUP Player files…");
            await Task.Run(() => TableInstaller.Extract(archivePath, stagingDir), ct);
            ct.ThrowIfCancellationRequested();
            InstallSystemFiles(Path.Combine(stagingDir, SystemFolderName), fullSystemDir);

            var registerScript = Path.Combine(fullSystemDir, "PinUpPlayerRegister.bat");
            status?.Invoke(
                "Starting PinUP Player registration and display setup (Windows will request administrator approval)…"
            );
            using var registration =
                Process.Start(
                    new ProcessStartInfo
                    {
                        FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
                        Arguments = $"/c \"\"{registerScript}\"\"",
                        WorkingDirectory = fullSystemDir,
                        UseShellExecute = true,
                        Verb = "runas",
                    }
                ) ?? throw new InvalidOperationException("PinUP Player registration didn't start.");
            await FuturePinballSetup.WaitForInstallerAsync(registration, ct);
            if (registration.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"PinUP Player registration exited with code {registration.ExitCode}."
                );
            }
        }
        finally
        {
            if (File.Exists(archivePath))
            {
                File.Delete(archivePath);
            }
            if (Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, recursive: true);
            }
        }
    }

    public static bool IsPlayerArchive(string archivePath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var entries = archive
                .Entries.Select(entry => entry.FullName.Replace('\\', '/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return entries.Contains("PinUPSystem/PinUpPlayer.exe")
                && entries.Contains("PinUPSystem/PinUpPlayerRegister.bat")
                && entries.Contains("ReadME.txt");
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            return false;
        }
    }

    public static void InstallSystemFiles(string sourceDir, string systemDir)
    {
        if (
            !File.Exists(Path.Combine(sourceDir, "PinUpPlayer.exe"))
            || !File.Exists(Path.Combine(sourceDir, "PinUpPlayerRegister.bat"))
        )
        {
            throw new InvalidDataException(
                "The PinUP Player package is missing its player or registration script."
            );
        }

        Directory.CreateDirectory(systemDir);
        foreach (
            var directory in Directory.EnumerateDirectories(
                sourceDir,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            var relative = Path.GetRelativePath(sourceDir, directory);
            Directory.CreateDirectory(Path.Combine(systemDir, relative));
        }

        foreach (
            var sourceFile in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories)
        )
        {
            var relative = Path.GetRelativePath(sourceDir, sourceFile);
            var destinationFile = Path.Combine(systemDir, relative);
            if (!File.Exists(destinationFile))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);
                File.Copy(sourceFile, destinationFile);
            }
        }
    }

    static void EnsureInstallLocation(string systemDir)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var protectedRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };
        if (protectedRoots.Any(root => IsSameOrChild(systemDir, root)))
        {
            throw new InvalidOperationException(
                "The official PinUP Player instructions say not to install in Program Files or Windows. Choose a user-writable PinUPSystem folder."
            );
        }
    }

    static bool IsSameOrChild(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return false;
        }

        var fullRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(path, fullRoot, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(
                fullRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            );
    }
}
