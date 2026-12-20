using VrTableManager.Services;

namespace SmokeTest;

public class CatalogTests : SmokeBase
{
    [Fact]
    public void CatalogLoads()
    {
        var games = Smoke.Games;
        var vrGames = games
            .Where(g => g.TableFiles!.Any(t => VpsCatalog.IsVpx(t) && VpsCatalog.IsVrReady(t)))
            .ToList();
        var fpGames = games.Where(g => g.TableFiles!.Any(t => t.TableFormat == "FP")).ToList();
        Console.WriteLine(
            $"catalog: {games.Count} games with supported tables, {vrGames.Count} VPX VR-ready, {fpGames.Count} with FP tables"
        );
        Check(games.Count > 500, "catalog loads");
        Check(vrGames.Count > 50, "VR filter finds tables");
    }
}
