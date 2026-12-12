using System.Text.RegularExpressions;

namespace VrTableManager.Services;

/// <summary>
/// A classic VPX install keeps table music in one shared Music folder, loose tracks and subfolders of
/// several tables together, that VPX reads for every table. A table folder has its own music\, so what a
/// table plays has to be picked out of the shared one. Scripts often build the names at run time
/// (<c>MusicSubDirectory &amp; "TNA" &amp; songnro &amp; ".mp3"</c>), so this goes by the string literals instead of PlayMusic calls:
/// <list type="bullet">
/// <item>a literal starting with a subfolder's name and a slash (<c>"TNA\"</c>) brings that whole subfolder;</item>
/// <item>on a line that names an audio extension (<c>".mp3"</c>), a literal that is a file's name brings that
/// file, and one that is the start of a file name (<c>"TNA"</c> → tna1.mp3 … tna10.mp3) brings those files.</item>
/// </list>
/// Nothing already in the table's music\ is replaced.
/// </summary>
public static partial class SharedMusic
{
    static readonly HashSet<string> AudioExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ogg",
        ".mp3",
        ".wav",
        ".flac",
    };

    /// <summary>
    /// Copies what the script plays from the shared Music folders into the table's music\.
    /// Returns the number of files copied, and whether the script looks like it plays audio files at all.
    /// </summary>
    public static (int Copied, bool UsesAudio) Copy(
        string script,
        IEnumerable<string> musicDirs,
        string tableFolder
    )
    {
        var dirs = musicDirs.Where(Directory.Exists).ToList();
        var usesAudio = false;
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folderLiterals = new List<string>();

        foreach (var line in script.Split('\n'))
        {
            if (line.TrimStart().StartsWith('\''))
            {
                continue;
            }
            var literals = Literal()
                .Matches(line)
                .Select(m => m.Groups[1].Value.Trim())
                .Where(l => l.Length > 0)
                .ToList();
            folderLiterals.AddRange(literals.Where(l => l.Contains('\\') || l.Contains('/')));
            if (!literals.Any(l => AudioExts.Contains(Path.GetExtension(l))))
            {
                continue;
            }

            usesAudio = true;
            foreach (var l in literals)
            {
                if (AudioExts.Contains(Path.GetExtension(l)))
                {
                    var file = l.Replace('/', '\\');
                    if (Path.GetFileNameWithoutExtension(file).Length > 0)
                    {
                        names.Add(file);
                    }
                }
                else if (
                    l.Length >= 3
                    && l.Any(char.IsLetter)
                    && l.IndexOfAny(['\\', '/', ':']) < 0
                )
                {
                    prefixes.Add(l);
                }
            }
        }

        var copied = 0;
        var dest = Path.Combine(tableFolder, "music");
        foreach (var dir in dirs)
        {
            // Subfolders the script names the start of a path with.
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var n = Path.GetFileName(sub);
                if (
                    folderLiterals.Any(l =>
                        l.StartsWith(n + "\\", StringComparison.OrdinalIgnoreCase)
                        || l.StartsWith(n + "/", StringComparison.OrdinalIgnoreCase)
                    )
                )
                {
                    copied += CopyMissing(sub, Path.Combine(dest, n));
                }
            }

            // Loose tracks.
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (!AudioExts.Contains(Path.GetExtension(f)))
                {
                    continue;
                }
                var fileName = Path.GetFileName(f);
                var stem = Path.GetFileNameWithoutExtension(f);
                if (
                    names.Contains(fileName)
                    || prefixes.Any(p => stem.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                )
                {
                    var to = Path.Combine(dest, fileName);
                    if (!File.Exists(to))
                    {
                        Directory.CreateDirectory(dest);
                        File.Copy(f, to);
                        copied++;
                    }
                }
            }
        }
        return (copied, usesAudio);
    }

    static int CopyMissing(string src, string dest)
    {
        var n = 0;
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            if (!AudioExts.Contains(Path.GetExtension(file)))
            {
                continue; // only music: a shared subfolder may hold other things
            }
            var to = Path.Combine(dest, Path.GetRelativePath(src, file));
            if (File.Exists(to))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
            n++;
        }
        return n;
    }

    [GeneratedRegex("\"([^\"\\r\\n]*)\"")]
    private static partial Regex Literal();
}
