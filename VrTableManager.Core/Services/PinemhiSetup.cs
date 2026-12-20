using System.IO.Compression;
using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>
/// Installs PINemHi from its own site: the zip the front page links to, unpacked into a folder of its own. It isn't
/// bundled or redistributed with this app.
/// </summary>
public static partial class PinemhiSetup
{
    /// <summary>Where a player picks their name and gets the code that goes with it.</summary>
    public const string JoinUrl = "https://www.pinemhi.com/join_form1.php";

    public static string DefaultDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VrTableManager",
            "PINemHi"
        );

    [GeneratedRegex(
        """href\s*=\s*["'](?<file>PINemHi[^"'/\\:]*?v(?<version>\d+(?:\.\d+)+)\.zip(?:\?[^"']*)?)["']""",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex ZipLink();

    /// <summary>The program's zip and version on the front page; null when the page doesn't link one.</summary>
    public static (Uri Url, string Version)? FindDownload(string html)
    {
        var link = ZipLink().Match(html);
        return link.Success
            ? (
                new Uri(new Uri(Pinemhi.Website), link.Groups["file"].Value),
                link.Groups["version"].Value
            )
            : null;
    }

    /// <summary>The zip holds PINemHi, at its top.</summary>
    public static bool IsArchive(string zip)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            var files = archive
                .Entries.Select(e => e.FullName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Pinemhi.Needed.All(files.Contains);
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// Downloads the current PINemHi into <paramref name="dir"/>, which must be empty or not there yet: an install
    /// that's already there has the player's account in it. Returns the version.
    /// </summary>
    public static async Task<string> InstallAsync(
        string dir,
        IProgress<double>? progress,
        Action<string>? status,
        CancellationToken ct
    )
    {
        status?.Invoke("Asking pinemhi.com for the current version…");
        var (url, version) =
            FindDownload(await Http.Client.GetStringAsync(Pinemhi.Website, ct))
            ?? throw new InvalidDataException(
                "pinemhi.com no longer links the download where it used to. Download it yourself from the site, unzip it, and choose the folder."
            );

        var zip = Path.Combine(Path.GetTempPath(), $"PINemHi-{Guid.NewGuid():N}.zip");
        try
        {
            status?.Invoke($"Downloading PINemHi {version}…");
            await Http.DownloadFileAsync(url.AbsoluteUri, zip, progress, ct);
            status?.Invoke("Unpacking PINemHi…");
            await Task.Run(() => Unpack(zip, dir), ct);
            return version;
        }
        finally
        {
            if (File.Exists(zip))
            {
                File.Delete(zip);
            }
        }
    }

    /// <summary>
    /// Unpacks a PINemHi zip into an empty folder, with the sample account and popup its settings ship with taken
    /// out, so it isn't mistaken for one that's been set up. A broken install (a program an antivirus removed) is
    /// made whole again, keeping its settings; a working one is left alone.
    /// </summary>
    public static void Unpack(string zip, string dir)
    {
        if (!IsArchive(zip))
        {
            throw new InvalidDataException("The downloaded file isn't PINemHi.");
        }

        var there = Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any();
        if (
            Pinemhi.IsInstall(dir)
            || (there && !Pinemhi.Needed.Any(f => File.Exists(Path.Combine(dir, f))))
        )
        {
            throw new InvalidOperationException(
                $"{dir} isn't empty. Choose it with BROWSE if PINemHi is already there."
            );
        }

        // Unpacked aside first, so a download that doesn't unpack leaves the folder as it was.
        var staging = dir.TrimEnd(Path.DirectorySeparatorChar) + ".new";
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        try
        {
            TableInstaller.Extract(zip, staging);
            var ini = Pinemhi.IniPath(dir);
            var hadSettings = File.Exists(ini);
            foreach (
                var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
            )
            {
                var to = Path.Combine(dir, Path.GetRelativePath(staging, file));
                if (hadSettings && to.Equals(ini, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Move(file, to, overwrite: true);
            }

            if (!hadSettings)
            {
                IniFile.SetMany(ini, "user", [("name", ""), ("code", "")]);
            }
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }
}
