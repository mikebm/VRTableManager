using System.Text.Json;
using System.Text.Json.Serialization;
using VrTableManager.Models;

namespace VrTableManager.Services;

/// <summary>Downloads and caches the Virtual Pinball Spreadsheet database.</summary>
public static class VpsCatalog
{
    const string DbUrl = "https://virtualpinballspreadsheet.github.io/vps-db/db/vpsdb.json";
    static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(45);

    static string CachePath => Path.Combine(AppSettings.DataDir, "vpsdb.json");

    /// <summary>The last load couldn't reach the spreadsheet and used the copy saved on this PC.</summary>
    public static bool UsingSavedCopy { get; private set; }

    /// <summary>When the saved copy was downloaded (local time), or null when there's none.</summary>
    public static DateTime? SavedAt =>
        File.Exists(CachePath) ? File.GetLastWriteTime(CachePath) : null;

    /// <summary>
    /// Every game in the already-downloaded catalog, with no network access and no filtering
    /// (the VR lobby uses it for backglass art). Null when there's no cache yet or it can't be read.
    /// </summary>
    public static List<VpsGame>? LoadCached(string? path = null)
    {
        path ??= CachePath;
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<List<VpsGame>>(stream, Json);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<List<VpsGame>> LoadAsync(
        bool forceRefresh,
        CancellationToken ct = default
    )
    {
        UsingSavedCopy = false;
        if (forceRefresh || IsSavedCopyStale)
        {
            try
            {
                // The shared client allows 30 minutes for big downloads; offline, the catalog shouldn't wait that long.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(FetchTimeout);
                var bytes = await Http.Client.GetByteArrayAsync(DbUrl, timeout.Token);
                // A captive portal or error page isn't the catalog: keep the saved copy.
                if (JsonSerializer.Deserialize<List<VpsGame>>(bytes, Json) is not { Count: > 0 })
                {
                    throw new InvalidDataException("The catalog download wasn't the catalog.");
                }
                var tmp = CachePath + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes, ct);
                File.Move(tmp, CachePath, overwrite: true);
            }
            catch when (File.Exists(CachePath) && !ct.IsCancellationRequested)
            {
                // Offline or GitHub hiccup: use the saved copy rather than failing, and say so.
                UsingSavedCopy = true;
            }
        }

        return await ReadSavedAsync(ct);
    }

    /// <summary>There's no saved copy, or it's old enough to download again.</summary>
    public static bool IsSavedCopyStale =>
        !File.Exists(CachePath) || DateTime.UtcNow - File.GetLastWriteTimeUtc(CachePath) >= MaxAge;

    /// <summary>
    /// The saved copy however old it is, as <see cref="LoadAsync"/> gives it, with no network access: what the app
    /// shows at once while a newer one downloads. Null when there's none or it can't be read.
    /// </summary>
    public static async Task<List<VpsGame>?> LoadSavedAsync()
    {
        try
        {
            return File.Exists(CachePath) && await ReadSavedAsync(default) is { Count: > 0 } games
                ? games
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    static async Task<List<VpsGame>> ReadSavedAsync(CancellationToken ct)
    {
        await using var stream = File.OpenRead(CachePath);
        var games = await JsonSerializer.DeserializeAsync<List<VpsGame>>(stream, Json, ct) ?? [];
        return games
            .Where(HasSupportedTables)
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsVpx(VpsTableFile t) =>
        string.Equals(t.TableFormat, "VPX", StringComparison.OrdinalIgnoreCase);

    public static bool IsFuturePinball(VpsTableFile t) =>
        string.Equals(t.TableFormat, "FP", StringComparison.OrdinalIgnoreCase);

    public static bool HasSupportedTables(VpsGame game) =>
        game.TableFiles?.Any(t => IsVpx(t) || IsFuturePinball(t)) == true;

    public static bool HasFeature(VpsFile f, string feature) =>
        f.Features?.Any(x => string.Equals(x, feature, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>VR-ready tables: tagged VR, or Hybrid (desktop/cab/VR in one file).</summary>
    public static bool IsVrReady(VpsTableFile t) => HasFeature(t, "VR") || HasFeature(t, "Hybrid");

    public static bool IsAdult(VpsTableFile t) => HasFeature(t, "Adult");
}

public static class Http
{
    public static readonly HttpClient Client = Create();

    static HttpClient Create()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("VrTableManager/0.1 (+https://github.com)");
        return c;
    }

    /// <summary>How long a download may go without receiving anything before it's given up as stuck.</summary>
    public static TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Downloads to <paramref name="dest"/>. A connection that stops sending (a VPN, firewall or antivirus holding
    /// it open) fails after <see cref="StallTimeout"/> with a <see cref="TimeoutException"/> instead of hanging.
    /// </summary>
    public static async Task DownloadFileAsync(
        string url,
        string dest,
        IProgress<double>? progress,
        CancellationToken ct
    )
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
        try
        {
            stall.CancelAfter(StallTimeout);
            using var resp = await Client.GetAsync(
                url,
                HttpCompletionOption.ResponseHeadersRead,
                stall.Token
            );
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength;
            await using var src = await resp.Content.ReadAsStreamAsync(stall.Token);
            await using var dst = File.Create(dest);
            var buffer = new byte[1 << 16];
            long read = 0;
            int n;
            stall.CancelAfter(StallTimeout);
            while ((n = await src.ReadAsync(buffer, stall.Token)) > 0)
            {
                stall.CancelAfter(StallTimeout);
                await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                read += n;
                if (total > 0)
                {
                    progress?.Report((double)read / total.Value);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"The download from {host} stopped: nothing arrived for {StallTimeout.TotalSeconds:0} seconds. "
                    + "A VPN, firewall or antivirus may be blocking it."
            );
        }
    }
}
