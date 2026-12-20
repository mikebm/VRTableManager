using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <summary>What one table launch needs from PINemHi.</summary>
/// <param name="UserDir">
/// For a table without a ROM: where its script writes the score. Its own call to romsub.exe is what the monitor
/// sees, so there is no stand-in window and no nvram folder.
/// </param>
/// <param name="Code">For a table without a ROM of its own: PINemHi's code for it, to go in the script it plays.</param>
/// <param name="Title">
/// The title for the stand-in VPinMAME window; null when a real one will be there (VPX's built-in PinMAME is off).
/// </param>
public sealed record PinemhiLaunch(
    string Dir,
    string Rom,
    string? Title,
    string? NvramDir,
    PinemhiPanel.Spec? Panel,
    string? UserDir = null,
    PinemhiRomless.Snippet? Code = null
)
{
    /// <summary>
    /// Before VPX starts: adds or removes the table's panel to match the settings, and says what the launch needs
    /// (null when PINemHi takes no part in it). Never throws: a table starts whether or not this works.
    /// </summary>
    public static PinemhiLaunch? Prepare(
        AppSettings s,
        string vpx,
        TableManifest? table,
        bool vr,
        Action<string> log
    )
    {
        var name = Path.GetFileName(vpx);
        if (!s.PinemhiEnabled)
        {
            Pinemhi.SetProblem(null); // a note from when it was on is no longer true
        }

        try
        {
            var wanted = table != null && Pinemhi.EnabledFor(s, table);
            string? rom = null,
                title = null,
                romless = null;
            PinemhiRomless.Snippet? code = null;
            if (wanted && Pinemhi.IsInstall(s.PinemhiDir))
            {
                var info = RomDetector.Inspect(vpx);
                rom = info.RomName;
                // A script's own name for its ROM: the nvram file and PINemHi go by the real one.
                if (rom != null && rom.Equals(table!.RomAlias, StringComparison.OrdinalIgnoreCase))
                {
                    rom = table.RomNames.FirstOrDefault() ?? rom;
                }

                if (info.UsesPinMame && rom != null)
                {
                    Pinemhi.Titles(s.PinemhiDir).TryGetValue(rom, out title);
                }

                if (title == null)
                {
                    romless = Pinemhi.RomlessName(vpx);
                    if (romless == null && table != null)
                    {
                        // The table's script has no call to romsub.exe of its own: PINemHi's code for it, if it has any.
                        var (found, reason) = Task.Run(() => PinemhiRomless.LookupAsync(table))
                            .GetAwaiter()
                            .GetResult();
                        code = found;
                        romless = found?.Rom;
                        if (found == null)
                        {
                            log($"{name}: PINemHi doesn't support this table ({reason})");
                        }
                    }
                }
            }

            // The panel's DMDs are given the built-in PinMAME as their source, so without it there's no panel.
            var panel = title != null && s.UseBuiltInPinmame && s.PinemhiPanel != Pinemhi.PanelOff;
            UpdatePanel(vpx, panel, vr, name, log);
            if (!OperatingSystem.IsWindows())
            {
                return null;
            }

            if (title == null)
            {
                return romless == null ? null : Romless(s, vpx, romless, log, code);
            }

            var builtIn = s.UseBuiltInPinmame;
            var own = Path.Combine(Path.GetDirectoryName(vpx)!, "pinmame");
            // A table without a pinmame folder of its own uses the shared one. Making it one would hide the shared
            // ROMs and scores from it.
            var shared = HighScores.SharedNvramDirs();
            if (!builtIn)
            {
                shared = shared.Reverse(); // VPinMAME's own setting says where it keeps them
            }

            var nvram =
                builtIn && Directory.Exists(own)
                    ? Path.Combine(own, "nvram")
                    : shared.FirstOrDefault(Directory.Exists);
            if (nvram == null)
            {
                log($"{name}: PINemHi skipped, no VPinMAME nvram folder was found");
                return null;
            }

            Directory.CreateDirectory(nvram);
            var spec =
                panel && vr && PinemhiTable.HasPanel(vpx)
                    ? new PinemhiPanel.Spec(
                        s.PinemhiDir,
                        rom!,
                        s.PinemhiPanel == Pinemhi.PanelRight,
                        PinemhiTable.ReadGeometry(vpx)
                    )
                    : null;
            return new PinemhiLaunch(
                s.PinemhiDir,
                rom!,
                builtIn ? title : null,
                Ascii(nvram),
                spec
            );
        }
        catch (Exception e)
        {
            log($"{name}: PINemHi skipped: {e.Message}");
            return null;
        }
    }

    /// <summary>A table without a ROM: its script calls romsub.exe, which it looks for in its own folder.</summary>
    static PinemhiLaunch? Romless(
        AppSettings s,
        string vpx,
        string table,
        Action<string> log,
        PinemhiRomless.Snippet? code
    )
    {
        var folder = Path.GetDirectoryName(vpx)!;
        var helper = Path.Combine(folder, "romsub.exe");
        if (!File.Exists(helper))
        {
            var source = Path.Combine(s.PinemhiDir, "romsub.exe");
            if (!File.Exists(source))
            {
                log($"{Path.GetFileName(vpx)}: PINemHi skipped, its folder has no romsub.exe");
                return null;
            }

            File.Copy(source, helper);
        }

        var user = UserFolder(s, vpx);
        Directory.CreateDirectory(user);
        return new PinemhiLaunch(s.PinemhiDir, table, null, null, null, Ascii(user), code);
    }

    /// <summary>
    /// VPX's <c>UserDirectory</c> for a table: the table's own <c>user</c> folder, or the one beside VPX.exe when VPX
    /// runs with its settings file there and none in its preferences folder.
    /// </summary>
    internal static string UserFolder(AppSettings s, string vpx)
    {
        var prefs = VpxIniLayers.PrefsFolder(s);
        var portable =
            (prefs == null || !File.Exists(Path.Combine(prefs, "VPinballX.ini")))
            && s.VpxDir.Length > 0
            && File.Exists(Path.Combine(s.VpxDir, "VPinballX.ini"));
        return Path.Combine(portable ? s.VpxDir : Path.GetDirectoryName(vpx)!, "user");
    }

    /// <summary>
    /// PINemHi's programs read their settings in the PC's own code page, so a folder with other characters in it is
    /// given by its short name where Windows has one.
    /// </summary>
    static string Ascii(string folder)
    {
        if (!OperatingSystem.IsWindows() || folder.All(char.IsAscii))
        {
            return folder;
        }

        var name = new char[1024];
        var length = GetShortPathName(folder, name, name.Length);
        return length > 0 && length < name.Length ? new string(name, 0, (int)length) : folder;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode)]
    static extern uint GetShortPathName(string path, char[] shortPath, int size);

    static void UpdatePanel(string vpx, bool wanted, bool vr, string name, Action<string> log)
    {
        try
        {
            if (!wanted)
            {
                // Only a table this app added one to has anything beside it to look for.
                if (File.Exists(vpx + ".pinemhi.json") || File.Exists(PinemhiTable.BackupPath(vpx)))
                {
                    if (PinemhiTable.Remove(vpx))
                    {
                        log($"{name}: took the PINemHi panel out of the table");
                    }
                }
            }
            else if (vr && !PinemhiTable.HasPanel(vpx))
            {
                if (PinemhiTable.Blocker(vpx) is { } why)
                {
                    log($"{name}: no PINemHi panel, {why}");
                }
                else
                {
                    PinemhiTable.Add(vpx);
                    log($"{name}: added the PINemHi panel to the table");
                }
            }
        }
        catch (Exception e)
        {
            log($"{name}: couldn't change the table for the PINemHi panel: {e.Message}");
        }
    }
}

/// <summary>
/// PINemHi's monitor for one game. The monitor knows a game is running from a window of class <c>MAME</c> titled
/// "VPinMAME: …", which VPX's built-in PinMAME doesn't make, so a hidden one stands in. The monitor is started
/// before VPX, sends the score when the window goes after VPX closes, and is stopped, so its hotkeys don't stay
/// taken. All of it runs on one thread of its own (the window's, and the holder of the lock that stops the next
/// launch cutting off a pending upload), which keeps this process alive until the score has gone.
/// </summary>
public sealed class PinemhiSession
{
    const string MonitorName = "pinemhi_rom_monitor";
    const string LockName = "VrTableManager.PINemHi";
    const int ElevationRequired = 740; // ERROR_ELEVATION_REQUIRED

    readonly ManualResetEventSlim ready = new();
    readonly ManualResetEventSlim started = new();
    Process? vpx;

    PinemhiSession() { }

    /// <summary>
    /// Starts the monitor and returns once it has read the table's score (or after a while without), so it
    /// has the score from before the game. Follow with <see cref="Watch"/> or <see cref="Abort"/>.
    /// </summary>
    public static PinemhiSession Begin(PinemhiLaunch launch, Action<string> log)
    {
        var session = new PinemhiSession();
        new Thread(() => session.Run(launch, log))
        {
            Name = "PINemHi",
            IsBackground = false,
        }.Start();
        session.ready.Wait(TimeSpan.FromSeconds(25));
        return session;
    }

    /// <summary>The game is running: the score is sent once this process exits.</summary>
    public void Watch(Process game)
    {
        try
        {
            vpx = Process.GetProcessById(game.Id); // a handle of its own: the caller disposes theirs
        }
        catch (ArgumentException) { } // already gone

        started.Set();
    }

    /// <summary>VPX didn't start.</summary>
    public void Abort() => started.Set();

    /// <summary>Puts back what a session that never finished (a crash, a power cut) left behind.</summary>
    public static void Sweep()
    {
        try
        {
            if (!OperatingSystem.IsWindows() || Pinemhi.ChangedDir() is not { } dir)
            {
                return;
            }

            using var mutex = new Mutex(false, LockName);
            if (!Acquire(mutex, TimeSpan.Zero))
            {
                return; // a game is running
            }

            try
            {
                var restart = Pinemhi.RestartNeeded();
                StopMonitors(dir);
                Pinemhi.RestoreSettings();
                PlaySession.Log(
                    "PINemHi: put its settings back after a session that didn't finish"
                );
                if (restart)
                {
                    StartAgain(dir, PlaySession.Log);
                }
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch (Exception e)
        {
            PlaySession.Log("PINemHi: couldn't tidy up: " + e.Message);
        }
    }

    static bool Acquire(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // its holder died; it's ours now
        }
    }

    void Run(PinemhiLaunch launch, Action<string> log)
    {
        try
        {
            using var mutex = new Mutex(false, LockName);
            // Long enough for an upload to finish, not so long that the next table seems stuck.
            if (!Acquire(mutex, TimeSpan.FromSeconds(8)))
            {
                log(
                    "PINemHi: skipped, the last game is still running or its score is still being sent"
                );
                return;
            }

            try
            {
                Session(launch, log);
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch (Exception e)
        {
            log("PINemHi: " + e.Message);
        }
        finally
        {
            ready.Set();
            vpx?.Dispose();
        }
    }

    void Session(PinemhiLaunch launch, Action<string> log)
    {
        // One from another folder is another install the player runs; two would fight over the same window.
        if (Monitors().Any(m => !SameFolder(m.Dir, launch.Dir)))
        {
            var unreadable = Monitors().Any(m => m.Dir.Length == 0);
            var why = unreadable
                ? "A PINemHi monitor is running that this app can't look at, most likely one started as administrator. Close it (or start it without administrator rights) and scores can be sent from here."
                : "A PINemHi monitor from another folder is already running. Close it, or choose that folder here, and scores can be sent from here.";
            log("PINemHi: skipped. " + why);
            Pinemhi.SetProblem(why);
            return;
        }

        // One the player keeps running from this folder (at sign-in, or from a front end) is started again
        // afterwards. One left by a session that never finished is this app's, not theirs.
        var restart =
            Pinemhi.ChangedDir() != null
                ? Pinemhi.RestartNeeded()
                : Monitors().Any(m => SameFolder(m.Dir, launch.Dir));
        var window = IntPtr.Zero;
        Process? monitor = null;
        try
        {
            StopMonitors(launch.Dir); // it reads its settings when it starts
            Pinemhi.ApplySettings(launch.Dir, launch.NvramDir, restart, launch.UserDir);
            var logPath = Pinemhi.LogPath(launch.Dir);
            // The player's log stays as it is; only what is added from here on is read as this game's.
            var from = LogLength(logPath);
            try
            {
                monitor = Process.Start(
                    new ProcessStartInfo(Path.Combine(launch.Dir, Pinemhi.MonitorExe))
                    {
                        WorkingDirectory = launch.Dir,
                        UseShellExecute = false,
                    }
                );
            }
            catch (Win32Exception e) when (e.NativeErrorCode == ElevationRequired)
            {
                const string why =
                    "PINemHi's monitor is set to run as administrator, which this app can't do for it. Right-click pinemhi_rom_monitor.exe, choose Properties, then Compatibility, and untick Run this program as an administrator.";
                log("PINemHi: skipped. " + why);
                Pinemhi.SetProblem(why);
                return;
            }

            Pinemhi.SetProblem(null);
            if (launch.Title != null && OperatingSystem.IsWindows())
            {
                window = CreateStandIn("VPinMAME: " + launch.Title);
                if (
                    !WaitFor(
                        logPath,
                        from,
                        t => t.Contains("score extracted"),
                        TimeSpan.FromSeconds(10)
                    )
                )
                {
                    log("PINemHi: its monitor didn't see the game; the score may not be sent");
                }
            }

            ready.Set();
            started.Wait();
            if (vpx == null)
            {
                return;
            }

            while (!vpx.WaitForExit(200))
            {
                Pump();
            }

            Thread.Sleep(3000); // PinMAME has written the nvram
            if (window != IntPtr.Zero)
            {
                DestroyWindow(window);
                window = IntPtr.Zero;
            }

            // A table without a ROM is over when its romsub.exe is gone. The monitor closes it only once no window
            // of VPX's kind is left anywhere, hidden ones and other programs' included, so it's closed here.
            if (launch.UserDir != null)
            {
                CloseRomsub(log);
            }

            if (!ReadLog(logPath, from).Contains("detected game", StringComparison.Ordinal))
            {
                log("PINemHi: its monitor never saw the game, so there's no score to send");
                return;
            }

            var finished = WaitFor(logPath, from, Finished, TimeSpan.FromSeconds(60));
            var said = ReadLog(logPath, from);
            log(
                !finished ? "PINemHi: no answer from its monitor after the game"
                : said.Contains("New score submitted") ? "PINemHi: new score sent"
                : "PINemHi: no new score to send"
            );
        }
        finally
        {
            if (window != IntPtr.Zero && OperatingSystem.IsWindows())
            {
                DestroyWindow(window);
            }

            Stop(monitor);
            Pinemhi.RestoreSettings();
            if (restart)
            {
                StartAgain(launch.Dir, log);
            }
        }
    }

    /// <summary>Starts the player's own monitor again, on its own settings and apart from this process.</summary>
    static void StartAgain(string dir, Action<string> log)
    {
        try
        {
            // Through the shell, so it holds none of this process's handles open.
            using var monitor = Process.Start(
                new ProcessStartInfo(Path.Combine(dir, Pinemhi.MonitorExe))
                {
                    WorkingDirectory = dir,
                    UseShellExecute = true,
                }
            );
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            log("PINemHi: couldn't start your monitor again: " + e.Message);
        }
    }

    /// <summary>The monitor's report of the game's end is complete (it closes it with a line of dashes).</summary>
    internal static bool Finished(string logText)
    {
        var exit = logText.IndexOf("detected exit", StringComparison.Ordinal);
        return exit >= 0 && logText.IndexOf("----------", exit, StringComparison.Ordinal) >= 0;
    }

    static void CloseRomsub(Action<string> log)
    {
        foreach (var romsub in Process.GetProcessesByName("romsub"))
        {
            using (romsub)
            {
                try
                {
                    romsub.Kill();
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    log($"PINemHi: its romsub.exe couldn't be closed: {e.Message}");
                }
            }
        }
    }

    static long LogLength(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    /// <summary>The log from byte <paramref name="from"/> on (all of it if the file has been cut shorter since).</summary>
    static string ReadLog(string path, long from)
    {
        try
        {
            // The monitor writes it while this reads.
            using var f = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            f.Seek(from <= f.Length ? from : 0, SeekOrigin.Begin);
            using var reader = new StreamReader(f);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    static bool WaitFor(string log, long from, Func<string, bool> until, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < limit)
        {
            if (until(ReadLog(log, from)))
            {
                return true;
            }

            Pump();
            Thread.Sleep(200);
        }

        return false;
    }

    static List<(Process Process, string Dir)> Monitors()
    {
        List<(Process, string)> found = [];
        foreach (var p in Process.GetProcessesByName(MonitorName))
        {
            try
            {
                found.Add((p, Path.GetDirectoryName(p.MainModule!.FileName)!));
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException)
            {
                // Running as administrator (its folder can't be read), or just gone.
                if (!p.HasExited)
                {
                    found.Add((p, ""));
                }
            }
        }

        return found;
    }

    static bool SameFolder(string a, string b) =>
        a.Length > 0
        && string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase
        );

    static void StopMonitors(string dir)
    {
        foreach (var (process, from) in Monitors())
        {
            if (SameFolder(from, dir))
            {
                Stop(process);
            }
        }
    }

    static void Stop(Process? p)
    {
        try
        {
            if (p is { HasExited: false })
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5000);
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
    }

    // ---- The stand-in window ----

    const uint ToolWindowNoActivate = 0x08000080;
    const uint OverlappedNotVisible = 0x00CF0000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public uint Style;
        public IntPtr WndProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    static IntPtr CreateStandIn(string title)
    {
        var user32 = NativeLibrary.Load("user32.dll");
        var instance = GetModuleHandle(null);
        var type = new WindowClass
        {
            // Windows' own handler, so there is no managed callback to keep alive.
            WndProc = NativeLibrary.GetExport(user32, "DefWindowProcW"),
            Instance = instance,
            ClassName = "MAME",
        };
        RegisterClass(ref type); // fails harmlessly when an earlier game registered it
        var window = CreateWindowEx(
            ToolWindowNoActivate,
            "MAME",
            title,
            OverlappedNotVisible,
            0,
            0,
            100,
            50,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero
        );
        return window != IntPtr.Zero
            ? window
            : throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    static void Pump()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        while (PeekMessage(out var message, IntPtr.Zero, 0, 0, 1))
        {
            DispatchMessage(ref message);
        }
    }

    [DllImport("user32.dll", EntryPoint = "RegisterClassW", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClass(ref WindowClass type);

    [DllImport(
        "user32.dll",
        EntryPoint = "CreateWindowExW",
        CharSet = CharSet.Unicode,
        SetLastError = true
    )]
    static extern IntPtr CreateWindowEx(
        uint exStyle,
        string className,
        string title,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param
    );

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    static extern bool PeekMessage(
        out Message message,
        IntPtr window,
        uint min,
        uint max,
        uint remove
    );

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    static extern IntPtr DispatchMessage(ref Message message);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);
}
