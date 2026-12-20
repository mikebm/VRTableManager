using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VrTableManager.Services;

/// <summary>
/// A pinball program this app can launch. Add a new class here (and to <see cref="Engines.All"/>)
/// to support another one, e.g. Pinball FX through UEVR.
/// </summary>
public interface IPinballEngine
{
    /// <summary>Matches <see cref="Models.TableManifest.Engine"/>.</summary>
    string Id { get; }
    string DisplayName { get; }
    bool SupportsDesktopMode { get; }

    /// <summary>One-line readiness summary for the Setup tab.</summary>
    string DescribeSetup(AppSettings s);

    /// <summary>Tables this engine owns that don't come from the file installer (e.g. store-bought tables).</summary>
    IEnumerable<InstalledTable> ListExtraTables(AppSettings s) => [];

    /// <summary>False when the tables belong to a store (Steam/Epic), so the app must not remove files.</summary>
    bool ManagesFiles => true;

    /// <summary>
    /// PuP packs live in one folder shared by all this engine's tables (a configured PUPVideos folder), not in each
    /// table's own folder, so a pack on disk can't be taken as belonging to one table.
    /// </summary>
    bool SharedPupFolder => false;

    /// <summary>False when the engine runs through OpenVR, so the OpenXR runtime check doesn't apply.</summary>
    bool UsesOpenXr => true;

    /// <summary>Starts the table and returns the process whose exit means "back to the picker".</summary>
    Task<Process> LaunchAsync(
        AppSettings s,
        InstalledTable table,
        PlayMode mode,
        CancellationToken ct
    );
}

public sealed class VpxEngine : IPinballEngine
{
    public string Id => Models.TableManifest.Vpx;
    public string DisplayName => "Visual Pinball X";
    public bool SupportsDesktopMode => true;

    public string DescribeSetup(AppSettings s) =>
        VpxSetup.InstalledVersion(s) is { } v
            ? $"Installed: {v}. {VpxSetup.DescribeOpenXrRuntime()}"
            : "Not installed.";

    public Task<Process> LaunchAsync(
        AppSettings s,
        InstalledTable table,
        PlayMode mode,
        CancellationToken ct
    ) =>
        // Off the caller's thread: preparing can copy a large table and wait for PINemHi's monitor.
        Task.Run(() => Launcher.StartVpx(s, table.TablePath, mode, table.Manifest));
}

public sealed class FuturePinballEngine : IPinballEngine
{
    public string Id => Models.TableManifest.FuturePinball;
    public string DisplayName => "Future Pinball (BAM)";

    public bool SupportsDesktopMode => true;
    public bool SharedPupFolder => true;

    // BAM-OpenVR goes through SteamVR on purpose.
    public bool UsesOpenXr => false;

    public string DescribeSetup(AppSettings s) => FpSetup.Describe(s);

    public Task<Process> LaunchAsync(
        AppSettings s,
        InstalledTable table,
        PlayMode mode,
        CancellationToken ct
    ) => Task.FromResult(Launcher.StartFp(s, table.TablePath, mode));
}

public static class Engines
{
    public static readonly IReadOnlyList<IPinballEngine> All =
    [
        new VpxEngine(),
        new FuturePinballEngine(),
        new PinballFxUevrEngine(),
        new PinballMUevrEngine(),
    ];

    public static IPinballEngine For(string id) => All.FirstOrDefault(e => e.Id == id) ?? All[0];
}
