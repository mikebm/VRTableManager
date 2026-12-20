using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class PlayStatsTests : SmokeBase
{
    [Fact]
    public async Task FavouritesAndPlayStats()
    {
        var root = Smoke.NewRoot();

        // ---- Favourites and play stats (shared by the manager and the lobby) ----
        {
            var sp = Path.Combine(root, "stats", "play-stats.json");
            var tA = Path.Combine(root, "A.vpx");
            var tB = Path.Combine(root, "B.vpx");
            var tC = Path.Combine(root, "C.vpx");
            PlayStats.Mutate(
                s =>
                {
                    s.RecordPlay(tA, DateTime.Now.AddHours(-3));
                    s.RecordPlay(tA, DateTime.Now.AddHours(-2));
                    s.RecordPlay(tB, DateTime.Now.AddHours(-1));
                    s.SetFavourite(tC, true);
                },
                sp
            );
            var st = PlayStats.Load(sp);
            Check(
                st.MostPlayed().SequenceEqual([tA, tB])
                    && st.Recent().SequenceEqual([tB, tA])
                    && st.Favourites().SequenceEqual([tC]),
                "most played / recently played / favourites"
            );
            Check(st.IsFavourite(tC.ToUpperInvariant()), "table paths compare case-insensitively");

            // Several processes counting at once (manager + lobby launcher) mustn't lose plays.
            await Task.WhenAll(
                Enumerable
                    .Range(0, 20)
                    .Select(_ =>
                        Task.Run(() => PlayStats.Mutate(s => s.RecordPlay(tB, DateTime.Now), sp))
                    )
            );
            Check(
                PlayStats.Load(sp).PlaysOf(tB) == 21,
                "concurrent play counting loses nothing (21 plays)"
            );
            PlayStats.Mutate(s => s.AddTime(tB, TimeSpan.FromMinutes(90)), sp);
            Check(Math.Abs(PlayStats.Load(sp).MinutesOf(tB) - 90) < 0.01, "time played adds up");

            // An old lobby-state.json with favourites/recent moves them into the shared stats.
            var legacyDir = Path.Combine(root, "legacy");
            Directory.CreateDirectory(legacyDir);
            var legacy = Path.Combine(legacyDir, "lobby-state.json");
            File.WriteAllText(
                legacy,
                $$"""{"Favourites":[{{JsonEsc(tA)}}],"Recent":[{{JsonEsc(tB)}},{{JsonEsc(tA)}}],"Filter":"Favourites","View":"wall","HeightOffset":0.05}"""
            );
            var migrated = LobbyState.Load(legacy);
            Check(
                migrated.IsFavourite(tA)
                    && migrated.Recent.SequenceEqual([tB, tA])
                    && migrated.View == "wall",
                "old lobby favourites and recents carried over"
            );
            Check(
                !File.ReadAllText(legacy).Contains("\"Favourites\":")
                    && !File.ReadAllText(legacy).Contains("\"Recent\":")
                    && PlayStats.Load(Path.Combine(legacyDir, "play-stats.json")).IsFavourite(tA),
                "lobby-state.json no longer keeps its own favourites"
            );
            Check(
                LobbyNav.Filters.Contains("Most played") && LobbyNav.Filters.Contains("Pinball M"),
                "lobby has Most played and Pinball M filters"
            );
        }
    }
}
