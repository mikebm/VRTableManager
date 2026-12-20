using System.IO.Compression;
using VrLobby.Tests;
using VrTableManager.Lobby;
using VrTableManager.Models;
using VrTableManager.Services;

namespace SmokeTest;

public class LobbyLibraryTests : SmokeBase
{
    [Fact]
    public void LibraryAndAzNavigationAndFilters()
    {
        var root = Smoke.NewRoot();
        var games = Smoke.Games;

        // 8. VR lobby: library, A–Z navigation, filters, saved state (shared Core code the Godot lobby uses)
        var fx = LobbyFixture.Create(Path.Combine(root, "lobby"));
        var lobbySettings = AppSettings.LoadFrom(fx.Settings);

        // Store games (Pinball FX / Pinball M) installed on this PC show up too; leave them out of the fixture counts.
        var lib = LobbyLibrary
            .Load(lobbySettings)
            .Where(t => ZenGames.For(t.Engine) == null)
            .ToList();
        Check(lib.Count == 103, $"lobby library: 100 VPX + hand-installed + 2 FP ({lib.Count})");
        var mmT = lib.Single(t => t.Id == fx.MedievalMadness);
        Check(
            mmT.Subtitle == "Visual Pinball X  ·  Williams 1997  ·  v2.1",
            "subtitle: " + mmT.Subtitle
        );
        Check(
            mmT.MissingRoms.SequenceEqual(["mm_109c"]) && mmT.ImgUrl == LobbyFixture.ArtUrl,
            "missing ROM and artwork from the manifest"
        );
        Check(
            lib.Any(t => t.Title == "Attack From Mars Hand" && t.Engine == TableManifest.Vpx)
                && lib.Count(t => t.Badge == "FP") == 2,
            "hand-installed table uses its folder name; FP tables badged"
        );
        Check(
            LobbyNav.LetterOf("The Getaway") == "G"
                && LobbyNav.LetterOf("24") == "#"
                && LobbyNav.LetterOf("x-men") == "X",
            "letters: 'The' skipped, digits under #, case-insensitive"
        );

        var lobbyState = LobbyState.Load(Path.Combine(root, "lobby-state.json"));
        var all = LobbyNav.Apply(lib, "All", lobbyState);
        Check(all.Groups.Count == 27 && all.Groups[13].Label == "M", "A–Z rail has # + 26 letters");
        var mIdx = all.Groups[13].Index;
        Check(all.List[mIdx].Title == "Mars Attacks", "M group starts at Mars Attacks");
        int at = 0,
            hops = 0;
        while (LobbyNav.GroupAt(all.Groups, at) != 13 && hops < 30)
        {
            at = LobbyNav.Jump(all.Groups, at, 1);
            hops++;
        }
        Check(at == mIdx && hops <= 13, $"reach M in {hops} jumps instead of {mIdx} single steps");
        Check(
            LobbyNav.Jump(all.Groups, mIdx + 2, -1) == mIdx,
            "up inside a group goes to its first table"
        );
        Check(
            LobbyNav.GroupAt(all.Groups, LobbyNav.Jump(all.Groups, mIdx, -1)) == 12,
            "up at a group start goes to the previous letter"
        );
        {
            var lastStart = all.Groups.Last(g => g.Index != -1).Index;
            var firstStart = all.Groups.First(g => g.Index != -1).Index;
            Check(
                LobbyNav.JumpWrap(all.Groups, all.List.Count - 1, 1) == firstStart,
                "down from the last letter wraps round to the first table"
            );
            Check(
                LobbyNav.JumpWrap(all.Groups, firstStart, -1) == lastStart,
                "up from the first letter wraps round to the last letter's start"
            );
            Check(
                LobbyNav.JumpWrap(all.Groups, mIdx, 1) == LobbyNav.Jump(all.Groups, mIdx, 1),
                "away from the ends, the wrapping jump is the plain jump"
            );
        }
        Check(
            LobbyNav.GroupForKey(all.Groups, 'm') == 13
                && LobbyNav.GroupForKey(all.Groups, '2') == 0,
            "typed keys map to letters, digits to #"
        );
        var letterRuns = all
            .List.Select(t => LobbyNav.Letters.IndexOf(LobbyNav.LetterOf(t.Title)))
            .ToList();
        Check(
            letterRuns.Zip(letterRuns.Skip(1)).All(p => p.First <= p.Second)
                && all.List.FindIndex(t => t.Title == "The Getaway")
                    < all.List.FindIndex(t => t.Title == "Gorgar"),
            "every rail letter is one contiguous run (\"The Getaway\" sorts under G, digits first)"
        );

        var maker = LobbyNav.Apply(lib, "Manufacturer", lobbyState);
        Check(
            maker
                .Groups.Select(g => g.Label)
                .SequenceEqual(["Bally", "Data East", "Gottlieb", "Stern", "Unknown", "Williams"]),
            "manufacturer groups"
        );
        var decade = LobbyNav.Apply(lib, "Decade", lobbyState);
        Check(
            decade
                .Groups.Select(g => g.Label)
                .SequenceEqual(["1970s", "1980s", "1990s", "2000s", "2010s", "2020s", "Unknown"]),
            "decade groups, no year last"
        );
        Check(
            LobbyNav.Apply(lib, "Future Pinball", lobbyState).List.Count == 2,
            "Future Pinball filter"
        );
        lobbyState.ToggleFavourite(all.List[5].Id);
        lobbyState.ToggleFavourite(all.List[50].Id);
        Check(LobbyNav.Apply(lib, "Favourites", lobbyState).List.Count == 2, "favourites filter");
        lobbyState.MarkPlayed(all.List[3].Id);
        lobbyState.MarkPlayed(all.List[9].Id);
        lobbyState.MarkPlayed(all.List[3].Id);
        Check(
            LobbyNav
                .Apply(lib, "Recently played", lobbyState)
                .List.Select(t => t.Id)
                .SequenceEqual([all.List[3].Id, all.List[9].Id]),
            "recently played: newest first, no duplicates"
        );
        Check(
            LobbyNav.LastPlayedIndex(all.List, lobbyState) == 3
                && LobbyNav.LastPlayedIndex(all.List.Where((_, i) => i != 3).ToList(), lobbyState)
                    == 8
                && LobbyNav.LastPlayedIndex(
                    LobbyNav.Apply(lib, "Favourites", lobbyState).List,
                    lobbyState
                ) == -1,
            "lobby opens on the last table played; the one before if this filter hasn't it; none → -1"
        );
        lobbyState.Filter = "Decade";
        lobbyState.View = "wall";
        lobbyState.Save();
        var reloaded = LobbyState.Load(Path.Combine(root, "lobby-state.json"));
        Check(
            reloaded.Favourites.Count == 2
                && reloaded.Recent.Count == 2
                && reloaded.Filter == "Decade"
                && reloaded.View == "wall",
            "lobby state survives a restart"
        );

        // Your collections from the manager, as lobby filters after the built-in ones.
        {
            var statePath = Path.Combine(root, "lobby-state.json");
            var colPath = TableCollections.PathBeside(statePath);
            TableCollections.Mutate(
                c =>
                {
                    c.Create("Party");
                    c.Set("Party", all.List[7].Id, true);
                    c.Set("Party", all.List[2].Id, true);
                    c.Create("Empty one");
                },
                colPath
            );
            var cs = LobbyState.Load(statePath);
            Check(
                LobbyNav
                    .FiltersFor(cs)
                    .Take(LobbyNav.Filters.Length + 2)
                    .SequenceEqual([.. LobbyNav.Filters, "Party", "Empty one"]),
                "lobby: collections are filters after the built-in ones"
            );
            var party = LobbyNav.Apply(lib, "Party", cs);
            Check(
                party.List.Select(t => t.Id).SequenceEqual([all.List[2].Id, all.List[7].Id])
                    && party.Groups.Count == 27,
                "lobby: a collection shows its tables A–Z, with the letter rail"
            );
            Check(
                LobbyNav.Apply(lib, "Empty one", cs).List.Count == 0
                    && LobbyText
                        .Empty("Empty one", lib.Count, cs.IsCollection("Empty one"))
                        .Contains("Collections")
                    && !cs.IsCollection("Favourites"),
                "lobby: an empty collection says how to fill it"
            );
            cs.Filter = "party";
            Check(
                !cs.KeepFilterValid() && cs.Filter == "Party",
                "lobby: a collection filter keeps the collection's spelling"
            );
            cs.Save();
            TableCollections.Mutate(c => c.Delete("Party"), colPath);
            Check(
                cs.RefreshCollections() && cs.KeepFilterValid() && cs.Filter == "All",
                "lobby: a collection deleted in the manager falls back to All"
            );
            Check(
                LobbyState.Load(statePath).Filter == "All",
                "lobby: a saved filter for a deleted collection loads as All"
            );
            File.Delete(colPath);
            // Smart collections in the lobby: a saved one, and ready-made ones only when they have something.
            TableCollections.Mutate(
                c => c.SaveSmart(new SmartRule { Name = "Bally only", Maker = "Bally" }),
                colPath
            );
            var ss = LobbyState.Load(statePath);
            var lobbyFilters = LobbyNav.FiltersFor(ss, lib);
            Check(
                lobbyFilters[^1] == "Bally only"
                    && lobbyFilters.Contains("Needs a ROM")
                    && LobbyNav.FiltersFor(ss).Length >= lobbyFilters.Length,
                "lobby: smart collections come last; ready-made ones are left out when empty"
            );
            var bally = LobbyNav.Apply(lib, "Bally only", ss);
            Check(
                ss.IsSmart("Bally only")
                    && bally.List.Count > 0
                    && bally.List.All(t => t.Manufacturer == "Bally")
                    && bally.List.Count == lib.Count(t => t.Manufacturer == "Bally"),
                $"lobby: a saved smart collection shows the tables it matches ({bally.List.Count})"
            );
            Check(
                LobbyNav.Apply(lib, "Needs a ROM", ss).List.All(t => t.MissingRoms.Count > 0)
                    && LobbyNav.Apply(lib, "Needs a ROM", ss).List.Any(t => t.Title == mmT.Title),
                "lobby: the ready-made Needs a ROM shows tables missing their ROM"
            );
            Check(
                LobbyText.Empty("Never played", lib.Count, false, true).Contains("fills itself"),
                "lobby: an empty smart collection says it fills itself"
            );
            // B from a ready-made smart one that's just emptied moves on to the next filter, not back to All.
            var allFilters = LobbyNav.FiltersFor(ss);
            var emptied = SmartCollections.BuiltInNames.FirstOrDefault(n =>
                !lobbyFilters.Contains(n)
            );
            if (emptied != null)
            {
                ss.Filter = emptied;
                var next = LobbyNav.NextFilter(ss, lib);
                Check(
                    next != "All"
                        && lobbyFilters.Contains(next)
                        && Array.IndexOf(allFilters, next) > Array.IndexOf(allFilters, emptied),
                    $"lobby: B from an emptied smart collection ({emptied}) moves on to {next}"
                );
            }
            else
            {
                Console.WriteLine(
                    "SKIP  lobby: B from an emptied smart collection (none empty in the fixture)"
                );
            }
            ss.Filter = "Decade";
            Check(
                LobbyNav.NextFilter(ss, lib)
                    == lobbyFilters[Array.IndexOf(lobbyFilters, "Decade") + 1],
                "lobby: B from Decade goes on to what comes after it (collections, then smart ones)"
            );

            // Handing the headset to a table: stay up while the runtime still draws the lobby.
            Check(
                !LobbyHandover.StepAside(false, LobbyShown.Hidden, 10)
                    && !LobbyHandover.StepAside(true, LobbyShown.Focused, 10),
                "hand-over: nothing to step aside for until the table runs and has the focus"
            );
            Check(
                !LobbyHandover.StepAside(true, LobbyShown.Hidden, 0.25)
                    && LobbyHandover.StepAside(true, LobbyShown.Hidden, 0.5),
                "hand-over: once the lobby isn't drawn, it steps aside within half a second"
            );
            Check(
                !LobbyHandover.StepAside(true, LobbyShown.Visible, 5)
                    && !LobbyHandover.StepAside(true, LobbyShown.Visible, 19.75)
                    && LobbyHandover.StepAside(
                        true,
                        LobbyShown.Visible,
                        LobbyHandover.VisibleGrace
                    ),
                "hand-over: still drawn while the table loads, the loading screen stays up (20 s at most)"
            );
            File.Delete(colPath);
            reloaded.Save(); // put back the state the checks below expect
        }
        Check(
            LobbyNav.RepeatInterval(0) == 0.3 && LobbyNav.RepeatInterval(3) == 0.05,
            "stick repeat speeds up from 0.3 s to 0.05 s"
        );

        // Lobby wording for play stats and empty filters
        var t0 = new DateTime(2026, 10, 18, 20, 0, 0);
        Check(
            LobbyText.Duration(0.4) == null
                && LobbyText.Duration(45) == "45 min"
                && LobbyText.Duration(200) == "3 h 20 min"
                && LobbyText.Duration(120) == "2 h",
            "time played formatting"
        );
        Check(
            LobbyText.Ago(t0.AddSeconds(-30), t0) == "just now"
                && LobbyText.Ago(t0.AddMinutes(-30), t0) == "30 min ago"
                && LobbyText.Ago(t0.AddHours(-5), t0) == "today"
                && LobbyText.Ago(t0.AddHours(-22), t0) == "yesterday"
                && LobbyText.Ago(t0.AddDays(-4), t0) == "4 days ago",
            "last-played formatting"
        );
        var textStats = new PlayStats();
        textStats.RecordPlay(@"C:\T\a.vpx", t0.AddMinutes(-30), TimeSpan.FromMinutes(45));
        Check(
            LobbyText.Stats(textStats, @"C:\T\a.vpx", t0)
                == "Played 1×  ·  45 min  ·  last played 30 min ago"
                && LobbyText.Stats(textStats, @"C:\T\b.vpx", t0) == "Not played yet",
            "stats line"
        );
        Check(
            LobbyText.Empty("Most played", 5).StartsWith("No plays counted")
                && LobbyText.Empty("Pinball M", 5).Contains("isn't installed")
                && LobbyText.Empty("All", 0).StartsWith("Install tables"),
            "empty-filter messages"
        );

        // Height adjustment (grip + stick in the lobby)
        var h = 0.0;
        for (var i = 0; i < 90; i++)
        {
            h = LobbyHeight.Step(h, 1.0, 1 / 90.0); // full stick up for 1 s
        }

        Check(Math.Abs(h - 0.3) < 1e-9, $"full stick moves 30 cm per second ({h:F3} m)");
        Check(LobbyHeight.Step(h, 0.1, 1.0) == h, "stick inside the dead zone doesn't drift");
        for (var i = 0; i < 900; i++)
        {
            h = LobbyHeight.Step(h, -1.0, 1 / 90.0); // 10 s down
        }

        Check(h == -LobbyHeight.Max, "clamped at −60 cm");
        Check(
            LobbyHeight.Clamp(double.NaN) == 0 && LobbyHeight.Clamp(5) == 0.6,
            "bad saved values are clamped"
        );
        Check(
            LobbyHeight.Format(0.12) == "Height +12 cm"
                && LobbyHeight.Format(-0.051) == "Height −5 cm"
                && LobbyHeight.Format(0.001) == "Height: default",
            "readout text"
        );
        reloaded.HeightOffset = 0.12;
        reloaded.Save();
        Check(
            LobbyState.Load(Path.Combine(root, "lobby-state.json")).HeightOffset == 0.12,
            "height survives a restart"
        );
        File.WriteAllText(Path.Combine(root, "bad-height.json"), """{"HeightOffset": 9}""");
        Check(
            LobbyState.Load(Path.Combine(root, "bad-height.json")).HeightOffset == LobbyHeight.Max,
            "out-of-range saved height is clamped on load"
        );
    }

    [Fact]
    public void CabinetArtSources()
    {
        var root = Smoke.NewRoot();
        var games = Smoke.Games;
        var fx = LobbyFixture.Create(Path.Combine(root, "lobby"));
        var lobbySettings = AppSettings.LoadFrom(fx.Settings);
        var lib = LobbyLibrary
            .Load(lobbySettings)
            .Where(t => ZenGames.For(t.Engine) == null)
            .ToList();
        var mmT = lib.Single(t => t.Id == fx.MedievalMadness);
        var lobbyState = LobbyState.Load(Path.Combine(root, "lobby-state.json"));

        // Cabinet art for the VR lobby: backglass from VPS, playfield from the table image, attract sound from the table folder
        VpsGame G(string id, string? img, params string?[] b2s) =>
            new()
            {
                Id = id,
                ImgUrl = img,
                B2sFiles = b2s.Select(u => new VpsFile { ImgUrl = u }).ToList(),
            };
        Check(
            LobbyArt.BackglassUrl(G("a", "game.webp", null, "", "b2s1.webp", "b2s2.webp"))
                == "b2s1.webp"
                && LobbyArt.BackglassUrl(G("b", "game.webp")) == "game.webp"
                && LobbyArt.BackglassUrl(G("c", null)) == null,
            "backglass: first backglass picture, else the game's image, else none"
        );
        var fullDmd = G("d", null, "photo.webp", "clean.webp");
        fullDmd.B2sFiles![0].Features = ["FullDMD"];
        var onlyFullDmd = G("e", null, "photo.webp");
        onlyFullDmd.B2sFiles![0].Features = ["FullDMD"];
        Check(
            LobbyArt.BackglassUrl(fullDmd) == "clean.webp"
                && LobbyArt.BackglassUrl(onlyFullDmd) == "photo.webp",
            "backglass: a listing not marked FullDMD comes first (those are mostly photos of a backbox)"
        );
        var bgIndex = LobbyArt.BackglassIndex([
            G("x", null, "bx.webp"),
            G("y", null),
            G("x", null, "dup.webp"),
        ]);
        Check(
            bgIndex.Count == 1 && bgIndex["x"] == "bx.webp",
            "backglass index skips games with no picture and duplicate ids"
        );
        var store = new LobbyTable(
            "pfx",
            TableManifest.PinballFx,
            "Pinball FX",
            "",
            "Zen",
            0,
            "header.jpg",
            [],
            new InstalledTable(new TableManifest { Engine = TableManifest.PinballFx }, root, root)
        );
        Check(
            LobbyArt.PlayfieldUrl(store) == null
                && LobbyArt.BackglassFor(store, bgIndex) == "header.jpg"
                && LobbyArt.PlayfieldUrl(mmT) == LobbyFixture.ArtUrl
                && LobbyArt.BackglassFor(mmT, bgIndex) == null,
            "store games' landscape header goes on the backglass; VPX table image on the playfield"
        );
        var mmFolder = Path.GetDirectoryName(fx.MedievalMadness)!;
        Check(LobbyArt.AttractSound(mmT) == null, "no sound file: no attract sound");
        Directory.CreateDirectory(Path.Combine(mmFolder, "music"));
        File.WriteAllBytes(Path.Combine(mmFolder, "music", "track01.ogg"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(mmFolder, "music", "Attract Loop.mp3"), [1, 2, 3]);
        Check(
            Path.GetFileName(LobbyArt.AttractSound(mmT)) == "Attract Loop.mp3",
            "attract sound prefers names like \"attract\""
        );
        Check(
            LobbyArt.AttractSound(lib.First(t => t.Badge == "FP")) == null,
            "no attract sound for Future Pinball (shared Tables folder)"
        );
        Check(
            VpsCatalog.LoadCached(Path.Combine(root, "missing.json")) == null,
            "no cached catalog: no backglass index, no network"
        );
    }
}
