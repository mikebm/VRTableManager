using System.Runtime.InteropServices;
using System.Text;

namespace VrTableManager.Services;

/// <summary>One monitor, as VPX names it in its display settings.</summary>
/// <param name="Id">What VPX saves for a display: the monitor's name and where it sits on the desktop, "LG TV [0, 0]".</param>
public sealed record Display(
    string Id,
    string Name,
    int X,
    int Y,
    int Width,
    int Height,
    bool Primary,
    bool Named = true
)
{
    public string Label => $"{Name}: {Width}x{Height}" + (Primary ? " (main)" : "");
}

/// <summary>The monitors Windows has on, named the way VPX (through SDL) names them.</summary>
public static partial class Displays
{
    public static IReadOnlyList<Display> All()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            return Query();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return [];
        }
    }

    static List<Display> Query()
    {
        var friendly = FriendlyNames();
        var found = new List<(string Device, int X, int Y, int W, int H, bool Primary)>();
        EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfo(monitor, ref info))
                {
                    found.Add(
                        (
                            info.Device,
                            info.Monitor.Left,
                            info.Monitor.Top,
                            info.Monitor.Right - info.Monitor.Left,
                            info.Monitor.Bottom - info.Monitor.Top,
                            (info.Flags & 1) != 0
                        )
                    );
                }
                return true;
            },
            IntPtr.Zero
        );
        return
        [
            .. found
                .OrderBy(f => f.X)
                .ThenBy(f => f.Y)
                .Select(f =>
                {
                    // A monitor whose name Windows didn't give can't be named the way VPX does, so it isn't one to save.
                    var known = friendly.TryGetValue(f.Device, out var found);
                    var name = known ? found! : "Unnamed monitor";
                    return new Display(
                        $"{name} [{f.X}, {f.Y}]",
                        name,
                        f.X,
                        f.Y,
                        f.W,
                        f.H,
                        f.Primary,
                        known
                    );
                }),
        ];
    }

    /// <summary>The monitor's own name by the display it's on ("\\.\DISPLAY1"), from Windows' display configuration.</summary>
    static Dictionary<string, string> FriendlyNames()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int paths = 0,
            modes = 0;
        byte[] pathBuffer = [],
            modeBuffer = [];
        // A screen plugged in between asking for the size and the data makes the buffer too small (122): ask again.
        for (var attempt = 0; ; attempt++)
        {
            if (GetDisplayConfigBufferSizes(2, out paths, out modes) != 0)
            {
                return result;
            }

            pathBuffer = new byte[paths * PathSize];
            modeBuffer = new byte[modes * ModeSize];
            var error = QueryDisplayConfig(
                2,
                ref paths,
                pathBuffer,
                ref modes,
                modeBuffer,
                IntPtr.Zero
            );
            if (error == 0)
            {
                break;
            }

            if (error != 122 || attempt >= 3)
            {
                return result;
            }
        }

        for (var i = 0; i < paths; i++)
        {
            var at = i * PathSize;
            // Source (the display) at 0: adapter LUID (8 bytes), id. Target (the monitor) at 20.
            var source = new byte[84];
            BitConverter.GetBytes(1).CopyTo(source, 0);
            BitConverter.GetBytes(source.Length).CopyTo(source, 4);
            Array.Copy(pathBuffer, at, source, 8, 8);
            Array.Copy(pathBuffer, at + 8, source, 16, 4);
            var target = new byte[420];
            BitConverter.GetBytes(2).CopyTo(target, 0);
            BitConverter.GetBytes(target.Length).CopyTo(target, 4);
            Array.Copy(pathBuffer, at + 20, target, 8, 8);
            Array.Copy(pathBuffer, at + 28, target, 16, 4);
            if (DisplayConfigGetDeviceInfo(source) != 0 || DisplayConfigGetDeviceInfo(target) != 0)
            {
                continue;
            }

            var device = Encoding.Unicode.GetString(source, 20, 64).TrimEnd('\0');
            var name = Encoding.Unicode.GetString(target, 36, 128).TrimEnd('\0');
            if (device.Length > 0 && name.Length > 0)
            {
                result[device] = name;
            }
        }
        return result;
    }

    const int PathSize = 72,
        ModeSize = 64;

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left,
            Top,
            Right,
            Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor,
            Work;
        public int Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EnumDisplayMonitors(
        IntPtr dc,
        IntPtr clip,
        MonitorEnumProc callback,
        IntPtr data
    );

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    static extern int GetDisplayConfigBufferSizes(int flags, out int paths, out int modes);

    [DllImport("user32.dll")]
    static extern int QueryDisplayConfig(
        int flags,
        ref int paths,
        byte[] pathBuffer,
        ref int modes,
        byte[] modeBuffer,
        IntPtr topology
    );

    [DllImport("user32.dll")]
    static extern int DisplayConfigGetDeviceInfo(byte[] request);
}
