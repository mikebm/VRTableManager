using System.Diagnostics;
using System.Text;
using VrTableManager.Lobby;

namespace VrTableManager.Services;

/// <summary>
/// The lobby to run: an exported <c>VrLobby.exe</c> (<paramref name="ProjectDir"/> null), or the Godot editor
/// running the VrLobby project in <paramref name="ProjectDir"/>.
/// </summary>
public sealed record LobbyProgram(string Exe, string? ProjectDir)
{
    public bool Exported => ProjectDir == null;

    /// <summary>The lobby's process name (it restarts itself under the same exe).</summary>
    public string ProcessName => Path.GetFileNameWithoutExtension(Exe);
}

/// <summary>
/// One-click start for the VR lobby (VrLobby, a Godot 4.7 .NET project in this repo).
/// A release ships it exported (<c>VrLobby\bin\VrLobby.exe</c> next to this app), which runs as it is.
/// Running from source: the first time, downloads the official Godot .NET editor from GitHub into the app's data
/// folder; every time, rebuilds the lobby's C# if its code changed, makes sure Godot has imported the project's
/// assets, then runs the project in it. The lobby launches tables back through this app (--play).
/// </summary>
public static class LobbyRunner
{
    public const string ExportedExe = "VrLobby.exe";

    /// <summary>
    /// Where a release puts the exported lobby, under this app's folder: <c>VrLobby\bin</c>, two folders down, which
    /// is how it runs on this app's .NET (the release lays that out like a .NET install in this app's folder, and an
    /// exported Godot lobby takes the folder two above its own for the install). Releases before 0.12 had it in
    /// <c>VrLobby</c> with a .NET of its own; an install updated from one still has that copy (the updater only adds
    /// and replaces files) until <see cref="RemoveOldExport"/> takes it away, and it's used only when there's no new one.
    /// </summary>
    public static readonly string[] ExportedDirs = [Path.Combine("VrLobby", "bin"), "VrLobby"];

    /// <summary>What a release before 0.12 put in VrLobby, all of it the old exported lobby.</summary>
    static readonly string[] OldExportFiles = ["VrLobby.exe", "VrLobby.console.exe", "VrLobby.pck"];

    static readonly string[] OldExportDirs = ["data_VrLobby_windows_x86_64", "dof"];

    /// <summary>
    /// On an install updated from a release before 0.12, removes the old exported lobby from VrLobby (about 200 MB
    /// with its own .NET), so it isn't run by mistake (a shortcut to it) and doesn't take the space. Only once the new
    /// lobby is in VrLobby\bin, and only those files and folders by name. Its exe goes first: while that lobby runs,
    /// Windows won't delete it, and nothing else is touched until a later start. Never throws; returns what it removed.
    /// </summary>
    public static List<string> RemoveOldExport(string? appDir = null)
    {
        var removed = new List<string>();
        try
        {
            var lobby = Path.Combine(appDir ?? AppContext.BaseDirectory, "VrLobby");
            var newExe = Path.Combine(lobby, "bin", ExportedExe);
            if (
                !File.Exists(newExe)
                || !File.Exists(Path.ChangeExtension(newExe, ".pck"))
                || !File.Exists(Path.Combine(lobby, OldExportFiles[0]))
            )
            {
                return removed;
            }

            foreach (var name in OldExportFiles)
            {
                var f = Path.Combine(lobby, name);
                if (File.Exists(f))
                {
                    File.Delete(f); // the exe first: in use (that lobby running), this stops here
                    removed.Add(f);
                }
            }
            foreach (var name in OldExportDirs)
            {
                var d = Path.Combine(lobby, name);
                if (Directory.Exists(d))
                {
                    // A link (none of ours were) goes alone, without what it points to.
                    Directory.Delete(
                        d,
                        recursive: !new DirectoryInfo(d).Attributes.HasFlag(
                            FileAttributes.ReparsePoint
                        )
                    );
                    removed.Add(d);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // In use or read-only (Program Files without admin rights): the next start tries again.
        }
        return removed;
    }

    /// <summary>The exported lobby a release ships next to this app, if there is one.</summary>
    public static string? FindExported(string? appDir = null)
    {
        foreach (var sub in ExportedDirs)
        {
            var dir = Path.Combine(appDir ?? AppContext.BaseDirectory, sub);
            var exe = Path.Combine(dir, ExportedExe);
            if (File.Exists(exe) && File.Exists(Path.Combine(dir, "VrLobby.pck")))
            {
                return exe;
            }
        }
        return null;
    }

    /// <summary>True when there is a lobby to run, exported or as a project.</summary>
    public static bool Available => FindExported() != null || FindLobbyDir() != null;

    /// <summary>
    /// The lobby, ready to start: the exported one as it is, else the project, after downloading Godot, rebuilding
    /// its code and importing its assets as needed.
    /// </summary>
    public static async Task<LobbyProgram> PrepareAsync(
        string? dotnetRoot,
        IProgress<double> progress,
        Action<string> status,
        CancellationToken ct
    )
    {
        if (FindExported() is { } exe)
        {
            return new LobbyProgram(exe, null);
        }

        var lobbyDir =
            FindLobbyDir()
            ?? throw new DirectoryNotFoundException(
                "Couldn't find the VR lobby next to this app. Unzip the release again, keeping VrLobby next to VrTableManager.exe."
            );
        var godot = await EnsureGodotAsync(progress, status, ct);
        if (NeedsBuild(lobbyDir))
        {
            await BuildAsync(lobbyDir, status, ct);
        }

        await ImportIfNeededAsync(godot, lobbyDir, dotnetRoot, status, ct);
        return new LobbyProgram(godot, lobbyDir);
    }

    public const string GodotVersion = "4.7.2-stable";
    const string GodotZip = $"Godot_v{GodotVersion}_mono_win64.zip";
    const string GodotUrl =
        $"https://github.com/godotengine/godot-builds/releases/download/{GodotVersion}/{GodotZip}";

    // Local, not Roaming: a 250 MB program shouldn't travel with a roaming Windows profile.
    static string GodotDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VrTableManager",
            "godot"
        );

    /// <summary>The VrLobby project folder: next to this app, or in a parent folder (the repo layout).</summary>
    public static string? FindLobbyDir()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            foreach (var candidate in new[] { Path.Combine(dir, "VrLobby"), dir })
            {
                if (
                    File.Exists(Path.Combine(candidate, "project.godot"))
                    && File.Exists(Path.Combine(candidate, "VrLobby.csproj"))
                )
                {
                    return candidate;
                }
            }

            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    /// <summary>The Godot .NET editor exe the app downloaded (not the _console one), if present.</summary>
    public static string? FindGodot()
    {
        if (!Directory.Exists(GodotDir))
        {
            return null;
        }

        return Directory
            .EnumerateFiles(GodotDir, "Godot_v*_mono_win64.exe", SearchOption.AllDirectories)
            .FirstOrDefault(f =>
                !f.EndsWith("_console.exe", StringComparison.OrdinalIgnoreCase)
                // An unpack cut short before this change could leave the exe without its .NET files.
                && Directory.Exists(Path.Combine(Path.GetDirectoryName(f)!, "GodotSharp"))
            );
    }

    public static async Task<string> EnsureGodotAsync(
        IProgress<double> progress,
        Action<string> status,
        CancellationToken ct
    )
    {
        if (FindGodot() is { } have)
        {
            return have;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "The one-click lobby start is Windows-only for now."
            );
        }

        var tmp = Path.Combine(Path.GetTempPath(), GodotZip);
        status($"Downloading Godot {GodotVersion} (.NET), 117 MB, one time…");
        await Http.DownloadFileAsync(GodotUrl, tmp, progress, ct);
        status("Unpacking Godot…");
        // Unpacked beside it and moved in whole: an unpack cut off halfway would otherwise leave the exe without its
        // .NET files, and FindGodot would take that for an install from then on.
        var staging = GodotDir + ".part";
        await Task.Run(
            () =>
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }

                TableInstaller.Extract(tmp, staging);
                if (Directory.Exists(GodotDir))
                {
                    Directory.Delete(GodotDir, recursive: true); // a broken one from before
                }

                // A virus scanner often has the fresh exe open for a moment, which blocks renaming the folder.
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        Directory.Move(staging, GodotDir);
                        break;
                    }
                    catch (Exception e)
                        when (attempt < 10 && e is IOException or UnauthorizedAccessException)
                    {
                        Thread.Sleep(500);
                    }
                }
            },
            ct
        );
        try
        {
            File.Delete(tmp);
        }
        catch { }
        return FindGodot()
            ?? throw new FileNotFoundException("Godot's exe wasn't in the download.");
    }

    static string LobbyDll(string lobbyDir) =>
        Path.Combine(lobbyDir, ".godot", "mono", "temp", "bin", "Debug", "VrLobby.dll");

    /// <summary>The shared library's source, present in a checkout of the repo but not in a release.</summary>
    static string CoreDir(string lobbyDir) =>
        Path.Combine(Path.GetDirectoryName(lobbyDir)!, "VrTableManager.Core");

    /// <summary>
    /// True when the lobby's compiled code is missing or older than any of its (or the shared library's) C# files.
    /// A release ships the lobby prebuilt without the shared library's source, so it can't be rebuilt there:
    /// its code is used as is. (Godot's first-run import writes new .cs.uid files, which would otherwise look
    /// like changed code.)
    /// </summary>
    public static bool NeedsBuild(string lobbyDir)
    {
        var dll = LobbyDll(lobbyDir);
        if (!File.Exists(dll))
        {
            return true;
        }

        var core = CoreDir(lobbyDir);
        if (!Directory.Exists(core))
        {
            return false;
        }

        var built = File.GetLastWriteTimeUtc(dll);
        return new[] { lobbyDir, core }
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs*", SearchOption.AllDirectories))
            .Where(f =>
                f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            )
            .Where(f =>
                !f.Contains(Path.DirectorySeparatorChar + ".godot" + Path.DirectorySeparatorChar)
                && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
            )
            .Any(f => File.GetLastWriteTimeUtc(f) > built);
    }

    public static async Task BuildAsync(
        string lobbyDir,
        Action<string> status,
        CancellationToken ct
    )
    {
        if (!Directory.Exists(CoreDir(lobbyDir)))
        {
            throw new InvalidOperationException(
                "The lobby's compiled code is missing from the VrLobby folder. Unzip the release again, keeping VrLobby next to VrTableManager.exe."
            );
        }

        status("Building the lobby…");
        var (code, output) = await RunAsync(
            DotnetExe(),
            ["build", Path.Combine(lobbyDir, "VrLobby.csproj"), "-nologo", "-v", "q"],
            lobbyDir,
            ct
        );
        if (code != 0)
        {
            var errors = output
                .Split('\n')
                .Where(l => l.Contains(" error "))
                .Take(3)
                .Select(l => l.Trim());
            throw new InvalidOperationException(
                "The lobby didn't build: "
                    + string.Join(" | ", errors.DefaultIfEmpty("dotnet build failed"))
            );
        }

        // The lobby's DOF helper, 64- and 32-bit (DofOutput finds it in DofBridge\bin). The lobby runs without it,
        // with DOF off, so a failure here doesn't stop it.
        var bridge = Path.Combine(lobbyDir, "..", "DofBridge", "DofBridge.csproj");
        if (File.Exists(bridge))
        {
            foreach (var platform in new[] { "AnyCPU", "x86" })
            {
                await RunAsync(
                    DotnetExe(),
                    [
                        "build",
                        bridge,
                        "-c",
                        "Release",
                        $"-p:Platform={platform}",
                        "-nologo",
                        "-v",
                        "q",
                    ],
                    lobbyDir,
                    ct
                );
            }
        }
    }

    /// <summary>Godot only reads imported assets when running a project; a fresh checkout has none (.godot isn't in git).</summary>
    public static async Task ImportIfNeededAsync(
        string godot,
        string lobbyDir,
        string? dotnetRoot,
        Action<string> status,
        CancellationToken ct
    )
    {
        if (Directory.Exists(Path.Combine(lobbyDir, ".godot", "imported")))
        {
            return;
        }

        status("Preparing the lobby's assets (first run)…");
        await RunAsync(
            ConsoleExe(godot),
            ["--headless", "--path", lobbyDir, "--import"],
            lobbyDir,
            ct,
            dotnetRoot
        );
    }

    /// <summary>
    /// Whether an exported lobby is already open, such as one started by a shortcut. (A lobby run from source is a
    /// Godot process like any other, so it can't be told.)
    /// </summary>
    public static bool IsRunning(LobbyProgram lobby) =>
        lobby.ProjectDir == null && Process.GetProcessesByName(lobby.ProcessName).Length > 0;

    /// <summary>
    /// The .NET the lobby runs on. An exported lobby (a release) finds its own (see <see cref="ExportedDirs"/>); run as
    /// a project it uses this app's, else the installed one. Error says why there's neither. Runs mklink and copies
    /// hostfxr.dll, so not for the UI thread.
    /// </summary>
    public static (string? Root, string? Error) Dotnet()
    {
        if (FindExported() != null)
        {
            return (null, null);
        }

        var root = LobbyDotnet.Prepare(
            AppContext.BaseDirectory,
            LobbyDotnet.DefaultRoot,
            Environment.Version.ToString(),
            out var why
        );
        if (root != null || LobbyDotnet.HasLobbyRuntime(LobbyDotnet.DotnetRoots()))
        {
            return (root, null);
        }

        return (
            null,
            $"The VR lobby couldn't use this app's own .NET ({why}) and no .NET 10 or newer is installed. Install \".NET Runtime 10\" for Windows x64 from "
                + LobbyDotnet.RuntimeUrl
                + ", then start the lobby again."
        );
    }

    /// <summary>Starts the lobby, on the app's bundled .NET when <paramref name="dotnetRoot"/> is set (<see cref="LobbyDotnet"/>).</summary>
    public static Process Start(LobbyProgram lobby, string? dotnetRoot, bool cabinet = false)
    {
        var psi = new ProcessStartInfo(lobby.Exe)
        {
            WorkingDirectory = WorkingDir(lobby),
            UseShellExecute = false,
        };
        foreach (var a in CabinetLobby.Args(lobby.ProjectDir, cabinet))
        {
            psi.ArgumentList.Add(a);
        }
        if (dotnetRoot != null)
        {
            LobbyDotnet.Apply(psi, dotnetRoot);
        }
        return Process.Start(psi) ?? throw new InvalidOperationException("Godot didn't start.");
    }

    /// <summary>
    /// Runs the lobby without a window to read every table ahead of time (VrLobby's PrepareTables), handing each
    /// line it prints to <paramref name="line"/> (off the UI thread). Below normal priority, so the PC stays usable
    /// meanwhile. Cancelling stops it; what it finished is kept. Returns its exit code.
    /// </summary>
    public static async Task<int> PrepareTablesAsync(
        LobbyProgram lobby,
        string? dotnetRoot,
        Action<string> line,
        CancellationToken ct
    )
    {
        var psi = new ProcessStartInfo(ConsoleExe(lobby.Exe))
        {
            WorkingDirectory = WorkingDir(lobby),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, // how PrepareTables writes its lines
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--headless");
        AddPath(psi, lobby);
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add("--prepare-tables");
        if (dotnetRoot != null)
        {
            LobbyDotnet.Apply(psi, dotnetRoot);
        }

        using var p =
            Process.Start(psi) ?? throw new InvalidOperationException("Godot didn't start.");
        try
        {
            p.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch
        { /* already gone, or not allowed: it runs at normal priority */
        }
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                line(e.Data);
            }
        };
        p.ErrorDataReceived += (_, _) => { }; // read, so a full error pipe can't stall it
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try
            {
                p.Kill(entireProcessTree: true); // the console exe runs Godot itself as its child
            }
            catch
            { /* already gone */
            }
            throw;
        }
        p.WaitForExit(); // the last lines' events
        return p.ExitCode;
    }

    /// <summary>
    /// The console wrapper beside a Godot exe, which passes the lobby's output on to a pipe: the editor's
    /// <c>…_console.exe</c>, or an export's <c>VrLobby.console.exe</c>. The exe itself when there's none.
    /// </summary>
    static string ConsoleExe(string exe)
    {
        var dir = Path.GetDirectoryName(exe)!;
        var name = Path.GetFileNameWithoutExtension(exe);
        foreach (var console in new[] { name + "_console.exe", name + ".console.exe" })
        {
            var path = Path.Combine(dir, console);
            if (File.Exists(path))
            {
                return path;
            }
        }
        return exe;
    }

    /// <summary>Where the lobby runs from: its project folder, or the exported exe's folder.</summary>
    static string WorkingDir(LobbyProgram lobby) =>
        lobby.ProjectDir ?? Path.GetDirectoryName(lobby.Exe)!;

    /// <summary>The editor needs the project to run; an exported lobby carries it in its .pck.</summary>
    static void AddPath(ProcessStartInfo psi, LobbyProgram lobby)
    {
        if (lobby.ProjectDir != null)
        {
            psi.ArgumentList.Add("--path");
            psi.ArgumentList.Add(lobby.ProjectDir);
        }
    }

    static string DotnetExe()
    {
        var pf = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "dotnet",
            "dotnet.exe"
        );
        return File.Exists(pf) ? pf : "dotnet";
    }

    static async Task<(int code, string output)> RunAsync(
        string exe,
        string[] args,
        string cwd,
        CancellationToken ct,
        string? dotnetRoot = null
    )
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        if (dotnetRoot != null)
        {
            LobbyDotnet.Apply(psi, dotnetRoot);
        }

        using var p =
            Process.Start(psi)
            ?? throw new InvalidOperationException($"Couldn't start {Path.GetFileName(exe)}.");
        var sb = new StringBuilder();
        var o = p.StandardOutput.ReadToEndAsync(ct);
        var e = p.StandardError.ReadToEndAsync(ct);
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Cancelled: stop the build or import too, rather than leave it running headless.
            try
            {
                p.Kill(entireProcessTree: true);
            }
            catch
            { /* already gone */
            }
            throw;
        }
        sb.Append(await o).Append(await e);
        return (p.ExitCode, sb.ToString());
    }
}
