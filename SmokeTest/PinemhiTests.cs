using System.Text;
using System.Text.RegularExpressions;
using VrTableManager.Models;
using VrTableManager.Services;

/// <summary>PINemHi: which tables use it, its settings files, the script block, the table edit and its boards.</summary>
public class PinemhiTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run(Smoke.NewRoot()));

    static byte[] Rec(string tag, byte[] data) =>
        [.. BitConverter.GetBytes(data.Length + 4), .. Encoding.ASCII.GetBytes(tag), .. data];

    static byte[] I32(int v) => BitConverter.GetBytes(v);

    static byte[] WStr(string s) =>
        [.. BitConverter.GetBytes(s.Length * 2), .. Encoding.Unicode.GetBytes(s)];

    // Settings, a drag point with its own ENDB, then the item's ENDB.
    static byte[] Flasher(string name, params byte[][] settings) =>
        [
            .. I32(20),
            .. Rec("NAME", WStr(name)),
            .. settings.SelectMany(b => b),
            .. Rec("DPNT", []),
            .. Rec("VCEN", new byte[8]),
            .. Rec("ENDB", []),
            .. Rec("ENDB", []),
        ];

    const string Script =
        "Option Explicit\r\nConst cGameName = \"afm_113b\"\r\nLoadVPM \"01560000\", \"WPC.VBS\", 3.26\r\n"
        + "Sub Table1_Init\r\n  Controller.GameName = cGameName\r\n  Controller.Run\r\nEnd Sub\r\n";

    static void Install(List<(bool, string)> results, string root)
    {
        var found = PinemhiSetup.FindDownload(
            "<a href=\"join_form1.php\">Join</a> <a href=\"PINemHi and PINemHi Leaderboard v3.6.8.zip?v3682\">Get</a>"
        );
        results.Add(
            (
                found is { Version: "3.6.8" }
                    && found.Value.Url.AbsoluteUri
                        == "https://www.pinemhi.com/PINemHi%20and%20PINemHi%20Leaderboard%20v3.6.8.zip?v3682",
                "PINemHi: the download link and version are read from the front page"
            )
        );
        results.Add(
            (
                PinemhiSetup.FindDownload("<a href=\"http://elsewhere/PINemHi v9.9.zip\">x</a>")
                    == null,
                "PINemHi: a link to another site isn't taken as the download"
            )
        );

        var zip = Path.Combine(root, "pinemhi-download.zip");
        using (
            var archive = System.IO.Compression.ZipFile.Open(
                zip,
                System.IO.Compression.ZipArchiveMode.Create
            )
        )
        {
            foreach (
                var name in new[]
                {
                    "pinemhi_rom_monitor.exe",
                    "PINemHi.exe",
                    "PINemHi_Leaderboard.exe",
                    "romfind.ini",
                    "pinemhi.ini",
                }
            )
            {
                using var w = new StreamWriter(archive.CreateEntry(name).Open());
                w.Write("[user]\r\nname=XXXXXX\r\ncode=YYYYYY\r\n");
            }
        }

        var dir = Path.Combine(root, "pinemhi-installed");
        PinemhiSetup.Unpack(zip, dir);
        results.Add(
            (
                Pinemhi.IsInstall(dir) && Pinemhi.Account(dir) == ("", false),
                "PINemHi: the download unpacks to a working folder with the sample account removed"
            )
        );

        Pinemhi.SetAccount(dir, "Player", "dummy");
        var refused = false;
        try
        {
            PinemhiSetup.Unpack(zip, dir);
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }

        results.Add(
            (
                refused && Pinemhi.Account(dir) == ("Player", true),
                "PINemHi: an install that's already there, with its account, isn't overwritten"
            )
        );

        File.Delete(Path.Combine(dir, "pinemhi_rom_monitor.exe")); // as an antivirus would
        PinemhiSetup.Unpack(zip, dir);
        results.Add(
            (
                Pinemhi.IsInstall(dir) && Pinemhi.Account(dir) == ("Player", true),
                "PINemHi: installing again repairs a broken install and keeps the account"
            )
        );

        PinemhiOptions.Save(
            dir,
            new Dictionary<string, bool> { ["best_scores"] = true, ["badges"] = false },
            7,
            ["Ann", "ann", "", "Bo=b;"],
            new Dictionary<string, string> { ["key"] = "F5", ["send_button"] = "" }
        );
        var ini = File.ReadAllText(Pinemhi.IniPath(dir));
        results.Add(
            (
                PinemhiOptions.Get(dir, "online", "best_scores") == "1"
                    && PinemhiOptions.Get(dir, "online", "badges") == "0"
                    && PinemhiOptions.Get(dir, "online", "top") == "7"
                    && PinemhiOptions.Friend(dir, 1) == "Ann"
                    && PinemhiOptions.Friend(dir, 2) == "Bob"
                    && PinemhiOptions.Friend(dir, 3) == ""
                    && PinemhiOptions.Get(dir, "keys", "key") == "F5"
                    && ini.Contains("top=7")
                    && Pinemhi.Account(dir) == ("Player", true)
                    && PinemhiOptions.ParseTop("0") == null
                    && PinemhiOptions.ParseTop("x") == null
                    && PinemhiOptions.ParseTop(" 12 ") == 12,
                "PINemHi: its lists, friends and keys are saved to its settings as Key=value, one name per slot, the account kept"
            )
        );

        var tables = Path.Combine(root, "pinemhi-loose");
        Directory.CreateDirectory(tables);
        var loose = Path.Combine(tables, "Loose.vpx");
        var other = Path.Combine(tables, "Other.vpx");
        File.WriteAllText(loose, "");
        File.WriteAllText(other, "");
        File.WriteAllText(Path.Combine(tables, "vrtm.json"), "{}"); // as one saved for a loose table
        TableInstaller.Remove(
            new InstalledTable(new TableManifest(), loose, tables) { SharedFolder = true }
        );
        results.Add(
            (
                !File.Exists(loose) && File.Exists(other),
                "removing a loose table deletes its file, never the tables folder"
            )
        );
    }

    static void Table(string vpx, string script, params byte[][] items)
    {
        using (var cfb = OpenMcdf.RootStorage.Create(vpx))
        {
            var game = cfb.CreateStorage("GameStg");
            cfb.CreateStorage("TableInfo");
            void Put(string name, byte[] bytes)
            {
                using var s = game.CreateStream(name);
                s.Write(bytes, 0, bytes.Length);
            }
            var code = Encoding.Latin1.GetBytes(script);
            Put("Version", I32(1081));
            Put(
                "GameData",
                [
                    .. Rec("SEDT", I32(items.Length)),
                    .. I32(4),
                    .. "CODE"u8,
                    .. I32(code.Length),
                    .. code,
                    .. Rec("ENDB", []),
                ]
            );
            for (var i = 0; i < items.Length; i++)
            {
                Put("GameItem" + i, items[i]);
            }

            Put("MAC", new byte[16]);
        }

        var mac = PinemhiTable.HashOf(vpx);
        using var root = OpenMcdf.RootStorage.Open(vpx, FileMode.Open, FileAccess.ReadWrite);
        using var stream = root.OpenStorage("GameStg").OpenStream("MAC");
        stream.Write(mac);
        stream.Flush();
        root.Flush();
    }

    static byte[]? Stream(string vpx, string name)
    {
        using var root = OpenMcdf.RootStorage.OpenRead(vpx);
        if (!root.OpenStorage("GameStg").TryOpenStream(name, out var s) || s == null)
        {
            return null;
        }

        using (s)
        {
            var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
    }

    static bool HashGood(string vpx) => Stream(vpx, "MAC")!.SequenceEqual(PinemhiTable.HashOf(vpx));

    public static List<(bool, string)> Run(string root)
    {
        var results = new List<(bool, string)>();
        var dir = Path.Combine(root, "pinemhi");
        var was = Environment.GetEnvironmentVariable("VRTM_DATA_DIR");
        Environment.SetEnvironmentVariable("VRTM_DATA_DIR", Path.Combine(dir, "data"));
        try
        {
            Settings(results, dir);
            TableEdit(results, dir);
            Install(results, dir);
            Romless(results, dir);
            Rows(results);
            RomlessCode(results, dir);
            World(results, dir);
        }
        finally
        {
            Environment.SetEnvironmentVariable("VRTM_DATA_DIR", was);
        }

        return results;
    }

    static void Settings(List<(bool, string)> results, string dir)
    {
        var install = Path.Combine(dir, "PINemHi");
        Directory.CreateDirectory(install);
        foreach (
            var exe in new[] { "pinemhi_rom_monitor.exe", "PINemHi.exe", "PINemHi_Leaderboard.exe" }
        )
        {
            File.WriteAllText(Path.Combine(install, exe), "");
        }

        File.WriteAllText(
            Path.Combine(install, "romfind.ini"),
            "; note\r\n[romfind]\r\nAttack From Mars (1.13b / S1.1)=afm_113b.nv\r\n"
        );
        const string ini =
            "; my notes\r\n[paths]\r\nVP=D:\\nvram\\\r\n[user]\r\nname=ME\r\ncode=dummy\r\n[keys]\r\n"
            + "key=L\r\nsend_button=1\r\n[display]\r\non_at_start=1\r\nautorotate=0\r\n";
        File.WriteAllText(Pinemhi.IniPath(install), ini);

        var s = new AppSettings { PinemhiDir = install, PinemhiEnabled = true };
        var table = new InstalledTable(
            new TableManifest { RomNames = ["afm_113b"] },
            Path.Combine(dir, "t.vpx"),
            dir
        );
        var off = !Pinemhi.EnabledFor(s, table.Manifest);
        s.PinemhiAllTables = true;
        var all = Pinemhi.EnabledFor(s, table.Manifest) && Pinemhi.Shows(s, table);
        table.Manifest.Pinemhi = false;
        var excluded = !Pinemhi.EnabledFor(s, table.Manifest);
        table.Manifest.Pinemhi = true;
        s.PinemhiAllTables = false;
        var one = Pinemhi.EnabledFor(s, table.Manifest);
        s.PinemhiEnabled = false;
        results.Add(
            (
                off && all && excluded && one && !Pinemhi.EnabledFor(s, table.Manifest),
                "PINemHi: a table uses it through its own choice or the all-tables one, and not with the switch off"
            )
        );
        s.PinemhiEnabled = true;
        table.Manifest.RomNames = ["unknown_rom"];
        results.Add(
            (
                Pinemhi.Titles(install)["AFM_113B"] == "Attack From Mars (1.13b / S1.1)"
                    && !Pinemhi.Shows(s, table),
                "PINemHi: the window title comes from romfind.ini, and a ROM that isn't there gets no badge"
            )
        );

        Pinemhi.ApplySettings(install, Path.Combine(dir, "nvram"), restart: true);
        var restart = Pinemhi.RestartNeeded();
        var during = File.ReadAllText(Pinemhi.IniPath(install));
        results.Add(
            (
                during.Contains("VP=" + Path.Combine(dir, "nvram") + Path.DirectorySeparatorChar)
                    && during.Contains("send_button=F18")
                    && during.Contains("on_at_start=0")
                    && during.Contains("; my notes\r\n")
                    && during.Contains("code=dummy"),
                "PINemHi: while a table plays its nvram folder and unused hotkeys are set, keeping comments and the account"
            )
        );
        // A change made meanwhile stays.
        IniFile.Set(Pinemhi.IniPath(install), "keys", "key", "K");
        Pinemhi.RestoreSettings();
        var after = File.ReadAllText(Pinemhi.IniPath(install));
        results.Add(
            (
                restart
                    && !Pinemhi.RestartNeeded()
                    && after.Contains("VP=D:\\nvram\\")
                    && after.Contains("send_button=1")
                    && after.Contains("on_at_start=1")
                    && after.Contains("key = K")
                    && Pinemhi.ChangedDir() == null
                    && File.ReadAllText(Pinemhi.IniPath(install) + ".vrtm-backup") == ini,
                "PINemHi: afterwards its settings go back, except one changed meanwhile; the first original is kept"
            )
        );

        table.Manifest.RomNames = ["afm_113b"];
        void Board(string folder, string file, string text)
        {
            var to = Path.Combine(Pinemhi.BoardsDir(install), folder);
            Directory.CreateDirectory(to);
            File.WriteAllText(Path.Combine(to, file), text);
        }
        Board(
            "TOP10_Personal",
            "afm_113b.txt",
            "PINEMHI ONLINE LEADERBOARD\r\n\r\n1   586.805.900   ME\r\n\r\n"
        );
        Board("TOP10_Best", "afm_113b.txt", "NOT SUPPORTED YET BY ONLINE PINEMHI LEADERBOARD");
        Board("TOP10_Cup", "cup.txt", "PINEMHI ONLINE LEADERBOARD\r\n\r\n<<< CUP >>>\r\n1 X\r\n");
        var pages = Leaderboards.PinemhiPages(s, table);
        results.Add(
            (
                pages
                    .Select(p => p.Title)
                    .SequenceEqual(["PINemHi: your best", "PINemHi: cup standings"])
                    && pages[0].Lines.SequenceEqual(["1   586.805.900   ME"])
                    && pages[1].Lines.Count == 2,
                "PINemHi: its downloaded boards become pages, without headings or unsupported ones"
            )
        );
    }

    static void Romless(List<(bool, string)> results, string dir)
    {
        var folder = Path.Combine(dir, "romless");
        Directory.CreateDirectory(folder);
        var install = Path.Combine(dir, "PINemHi");
        var vpx = Path.Combine(folder, "tna.vpx");
        // As pinemhi.com's snippet does it.
        Table(
            vpx,
            "Dim fakerom\r\nfakerom = \"tna\"\r\ndim shell\r\nset shell=createobject(\"wscript.shell\")\r\n"
                + "shell.run \"romsub \" & fakerom,0\r\n"
        );
        var plain = Path.Combine(folder, "plain.vpx");
        Table(plain, "' shell.run \"romsub \" & fakerom,0\r\n");
        var literal = Path.Combine(folder, "literal.vpx");
        Table(literal, "CreateObject(\"WScript.Shell\").Run \"romsub.exe batman66\", 0\r\n");
        results.Add(
            (
                Pinemhi.RomlessName(vpx) == "tna"
                    && Pinemhi.RomlessName(literal) == "batman66"
                    && Pinemhi.RomlessName(plain) == null,
                "PINemHi: a table without a ROM is known by the name its script gives romsub"
            )
        );

        var s = new AppSettings
        {
            PinemhiDir = install,
            PinemhiEnabled = true,
            PinemhiAllTables = true,
        };
        var table = new InstalledTable(new TableManifest(), vpx, folder);
        var other = new InstalledTable(new TableManifest(), plain, folder);
        var boards = Path.Combine(Pinemhi.BoardsDir(install), "TOP10_Best");
        Directory.CreateDirectory(boards);
        File.WriteAllText(Path.Combine(boards, "tna.txt"), "1   5.000   ME\r\n");
        results.Add(
            (
                Pinemhi.Shows(s, table)
                    && !Pinemhi.Shows(s, other)
                    && Leaderboards
                        .PinemhiPages(s, table)
                        .Any(p => p.Title == "PINemHi: world best"),
                "PINemHi: a table without a ROM gets its badge and boards"
            )
        );

        var ini = Pinemhi.IniPath(install);
        string Vp() => IniFile.ReadSection(ini, "paths").First(x => x.Key == "VP").Value;
        var had = Vp();
        var user = Path.Combine(folder, "user");
        IniFile.Set(ini, "paths", "VP", had); // spaced, as an earlier version left it
        Pinemhi.ApplySettings(install, null, userDir: user);
        var during = File.ReadAllText(ini);
        var kept = Vp() == had;
        Pinemhi.RestoreSettings();
        results.Add(
            (
                during.Contains("\nUSER=" + user + Path.DirectorySeparatorChar)
                    && !Regex.IsMatch(during, @"(?m)^(VP|USER|key|send_button) +=")
                    && kept
                    && !File.ReadAllText(ini).Contains(user),
                "PINemHi: for one, its score folder is the table's user folder while it plays, and no nvram one is set"
            )
        );
    }

    // Saved pages in the site's shape; nothing is asked of pinemhi.com.
    static void World(List<(bool, string)> results, string dir)
    {
        const string list =
            "<select name=\"game\"><option value='Batman'>Batman</option>"
            + "<option value='Batman 66'>Batman 66</option>"
            + "<option value='The Addams Family'>The Addams Family</option></select>";
        static string Page(string rom) =>
            "<table class=\"leaderboard-table\">\n<tr>\n<th>Pos.</th></tr>\n"
            + "<tr><td class='x'>1</td><td>1.000.000</td><td>A &amp; B</td>"
            + $"<td><span>{rom}</span></td><td>2026-05-19 02:27:35</td></tr></table>"
            + "<table class=\"leaderboard-table\"><tr><td>1</td></tr></table>";

        List<string> asked = [];
        WorldScores.Fetch fetch = (url, form) =>
        {
            asked.Add(form?["game"] ?? "list");
            return Task.FromResult(
                form == null ? list : Page(form["game"] == "Batman 66" ? "bm66_1" : "btmn_106")
            );
        };
        InstalledTable Table(string name, params string[] roms) =>
            new(
                new TableManifest { GameName = name, RomNames = [.. roms] },
                Path.Combine(dir, "w.vpx"),
                dir
            );
        var s = new AppSettings { PinemhiDir = "" };
        WorldBoard Look(InstalledTable t) =>
            WorldScores.LookupAsync(s, t, fetch).GetAwaiter().GetResult();

        var first = Look(Table("Batman (66 Premium) (Stern 2016)", "bm66_2"));
        results.Add(
            (
                first.Rows.Count == 1
                    && first.Rows[0] == new ScoreRow("1", "A & B", "1.000.000", "2026-05-19")
                    && asked.SequenceEqual(["list", "Batman 66"]),
                "world scores: only the table opened is looked up"
            )
        );
        Look(Table("Batman (66 Premium) (Stern 2016)", "bm66_2"));
        results.Add((asked.Count == 2, "world scores: opening it again uses the saved answer"));
        results.Add(
            (
                Look(Table("Batman (Stern 2008)", "bdk_294")).Note == WorldScores.NoList
                    && Look(Table("Nothing Like It (Original 2020)")).Note == WorldScores.NoList,
                "world scores: another game of the same name, or none, shows no board"
            )
        );
        results.Add(
            (
                Look(Table("Disney Batman 66 Deluxe (Stern 2016)", "bm66_2")).Rows.Count == 1
                    && Look(Table("Disney Batman 66 (Original 2020)")).Note == WorldScores.NoList,
                "world scores: a shortened name needs the ROMs to agree"
            )
        );
        // A catalog table keeps maker and year apart from its name.
        var catalog = WorldScores.Names("World Cup Soccer", "Bally", 1994).ToList();
        results.Add(
            (
                catalog.Contains("World Cup Soccer 94")
                    && catalog.Contains("World Cup Soccer (Bally)"),
                "world scores: the catalog's maker and year are part of the name"
            )
        );
        var original = Look(Table("Batman (Original 2020)"));
        results.Add(
            (
                original.Note == WorldScores.NoList,
                "world scores: an original doesn't show a real machine's board"
            )
        );
        // A page that only mentions the board in its styles isn't one, and nothing of it is kept.
        var error = new InstalledTable(
            new TableManifest { GameName = "The Addams Family" },
            Path.Combine(dir, "w.vpx"),
            dir
        );
        var bad = WorldScores
            .LookupAsync(
                s,
                error,
                (_, _) => Task.FromResult("<style>.leaderboard-table{}</style>Error")
            )
            .GetAwaiter()
            .GetResult();
        results.Add(
            (
                bad.Note == WorldScores.NoAnswer
                    && !File.Exists(
                        Path.Combine(AppSettings.DataDir, "world-scores", "addamsfamily.html")
                    ),
                "world scores: an error page isn't kept as a board"
            )
        );
        results.Add(
            (
                WorldScores
                    .Matches(
                        WorldScores.Games(list),
                        WorldScores.Names("Addams Family, The (Bally 1992)")
                    )
                    .SequenceEqual(["The Addams Family"]),
                "world scores: \"Addams Family, The\" is \"The Addams Family\""
            )
        );
    }

    // A table without a ROM: PINemHi's code for it, read from a page of the same shape, with no request made.
    static void RomlessCode(List<(bool, string)> results, string dir)
    {
        const string list =
            "<select name=\"gamename\"><option value='The Matrix'>The Matrix</option>"
            + "<option value='Batman 66'>Batman 66</option></select>";
        const string page =
            "<html><body><select name=\"gamename\"></select><div class=\"code-container\">"
            + "<h2 class=\"box-title\">The Matrix</h2>"
            + "<span>⚠️&nbsp;Insert the code below after line 1078 Loadhs  *** DO NOT COPY THIS LINE ***</span>\n"
            + "fakerom = &quot;matrix&quot;\nshell.run &quot;romsub &quot; &amp; fakerom,0\n"
            + "<span>⚠️&nbsp;and also insert the code below in Sub Table1_Exit after the Savehs line *** DO NOT COPY THIS LINE ***</span>\n"
            + "rsoff = 1\n</div></body></html>";
        const string script =
            "Sub Table1_Init()\r\n    Loadhs\r\nEnd Sub\r\n\r\nSub Table1_Exit\r\n    Savehs\r\nEnd Sub\r\n";

        var code = PinemhiRomless.Parse(page);
        results.Add(
            (
                code != null
                    && code.Game == "The Matrix"
                    && code.Rom == "matrix"
                    && code.Parts.Count == 2
                    && code.Parts[0] is { Sub: null, Anchor: "Loadhs" }
                    && code.Parts[1] is { Sub: "Table1_Exit", Anchor: "Savehs" },
                "romless code: the page's two parts and the ROM name are read"
            )
        );

        var withCode = PinemhiRomless.TryWithScript(script, code, out var missing);
        results.Add(
            (
                missing == null
                    && withCode.Contains("(begin)")
                    && PinemhiRomless.TryWithScript(withCode, code, out _) == withCode
                    && PinemhiRomless.Without(withCode) == script,
                "romless code: it goes in after its lines, once, and comes out exactly"
            )
        );
        var lacking = PinemhiRomless.TryWithScript(
            script.Replace("Savehs", "Other"),
            code,
            out var gone
        );
        results.Add(
            (
                gone == "Savehs" && lacking == script.Replace("Savehs", "Other"),
                "romless code: a script without its line gets none of it"
            )
        );

        // A table that zeroes Score when a game ends, and keeps the finished one in LastScore.
        const string zeroes = "Dim LastScore(4)\r\nLastScore(0)=0\r\n";
        var kept = PinemhiRomless.WithScript(zeroes + script, code);
        results.Add(
            (
                kept.Contains("Then Score(0) = LastScore(0)")
                    && PinemhiRomless.Without(kept) == zeroes + script
                    && !withCode.Contains("LastScore"),
                "romless code: a cleared score is taken from the table's last game"
            )
        );

        var table = new TableManifest
        {
            GameName = "The Matrix",
            Manufacturer = "Original",
            Year = 2026,
        };
        var asked = new List<string>();
        WorldScores.Fetch fetch = (url, form) =>
        {
            asked.Add(url.Split('/')[^1] + (form?["gamename"] is { } g ? ":" + g : ""));
            return Task.FromResult(url.EndsWith("code.php") ? list : page);
        };
        var (found, reason) = PinemhiRomless.LookupAsync(table, fetch).GetAwaiter().GetResult();
        results.Add(
            (
                found?.Rom == "matrix"
                    && reason == null
                    && PinemhiRomless.ListedName(table) == "The Matrix"
                    && asked.SequenceEqual(["code.php", "code_show.php:The Matrix"]),
                "romless code: looked up for the one table, then kept"
            )
        );
        PinemhiRomless.LookupAsync(table, fetch).GetAwaiter().GetResult();
        results.Add((asked.Count == 2, "romless code: a second look uses the kept copies"));
        var notListed = PinemhiRomless
            .LookupAsync(
                new TableManifest
                {
                    GameName = "Nothing Like It",
                    Manufacturer = "Original",
                    Year = 2020,
                },
                fetch
            )
            .GetAwaiter()
            .GetResult();
        results.Add(
            (
                notListed.Code == null && notListed.Reason == PinemhiRomless.NotListed,
                "romless code: a table the site has no code for says so"
            )
        );
    }

    static void Rows(List<(bool, string)> results)
    {
        var board = ScoreRows.Board([
            "<<< Attack From Mars >>>",
            "TOP 10 Highest Scores",
            "1   102.078.680.080                   LKbr  2026-05-19 02:27:35",
            "2    ALE 54 (VPA Team)      20.180 Points",
        ]);
        results.Add(
            (
                board.Count == 3
                    && board[0].IsHeading
                    && board[1] == new ScoreRow("1", "LKbr", "102.078.680.080", "2026-05-19")
                    && board[2] == new ScoreRow("2", "ALE 54 (VPA Team)", "20.180 Points", ""),
                "scores window: a PINemHi board's lines become ranked rows under their heading"
            )
        );

        var local = ScoreRows.Local([
            new("Grand Champion", "abc", 7_500_000_000),
            new("First", "def", 7_000_000_000),
            new("Loop Champion", "ghi", 0),
        ]);
        results.Add(
            (
                local.Count == 4
                    && local[0].IsChampion
                    && local[0].Value == "7,500,000,000"
                    && local[1] == new ScoreRow("1", "DEF", "7,000,000,000", "")
                    && local[2].IsHeading
                    && local[2].Hint.Length > 0
                    && local[3].Note == "Loop Champion"
                    && !local[3].IsChampion,
                "scores window: only the grand champion is starred; other titles sit under their own heading"
            )
        );
    }

    static void TableEdit(List<(bool, string)> results, string dir)
    {
        results.Add(
            (
                Convert.ToHexString(PinemhiTable.Md2("abc"u8.ToArray()))
                    == "DA853B0D3F88D99B30283A69E6DED6BB",
                "PINemHi panel: MD2, VPX's table hash, matches RFC 1319"
            )
        );

        var vpx = Path.Combine(dir, "panel.vpx");
        var dmd = Flasher("DMD", Rec("IDMD", I32(1)));
        var art = Flasher("Art", Rec("IDMD", I32(0)));
        Table(vpx, Script, dmd, art);
        var original = File.ReadAllBytes(vpx);
        results.Add(
            (PinemhiTable.Blocker(vpx) == null, "PINemHi panel: a PinMAME table with a DMD flasher")
        );

        PinemhiTable.Add(vpx);
        var sourced = Encoding.Latin1.GetString(Stream(vpx, "GameItem0")!);
        results.Add(
            (
                PinemhiTable.HasPanel(vpx)
                    && Stream(vpx, "GameItem2") != null
                    && BitConverter.ToInt32(Stream(vpx, "GameData")!, 8) == 3
                    && sourced.Contains("ctrl://PinMAME/display?id=0")
                    && !sourced.Contains("IDMD\u0001") // only the drag point's own stays
                    && sourced.EndsWith("ENDB")
                    && Stream(vpx, "GameItem1")!.SequenceEqual(art)
                    && HashGood(vpx)
                    && File.ReadAllBytes(PinemhiTable.BackupPath(vpx)).SequenceEqual(original),
                "PINemHi panel: added with its count and hash, the DMD given PinMAME as source, the original kept"
            )
        );
        results.Add(
            (
                VpuRemix.PatchSource(vpx) == PinemhiTable.BackupPath(vpx),
                "PINemHi panel: a remix patch reads the kept original"
            )
        );

        PinemhiTable.Remove(vpx);
        results.Add(
            (
                File.ReadAllBytes(vpx).SequenceEqual(original)
                    && !File.Exists(PinemhiTable.BackupPath(vpx)),
                "PINemHi panel: removing it from an unchanged table restores the original byte for byte"
            )
        );

        PinemhiTable.Add(vpx);
        File.SetLastWriteTimeUtc(vpx, DateTime.UtcNow.AddMinutes(1)); // changed since
        PinemhiTable.Remove(vpx);
        results.Add(
            (
                !PinemhiTable.HasPanel(vpx)
                    && Stream(vpx, "GameItem2") == null
                    && Stream(vpx, "GameItem0")!.SequenceEqual(dmd)
                    && HashGood(vpx),
                "PINemHi panel: removing it from a changed table undoes only what was added"
            )
        );

        // A DMD fix made over the panel: patches and the fix's undo still get the file from before both.
        var fix = VrDmdFix.BackupPath(vpx);
        var unfixed = File.ReadAllBytes(vpx);
        PinemhiTable.Add(vpx);
        File.Copy(vpx, fix);
        File.SetLastWriteTimeUtc(vpx, DateTime.UtcNow.AddMinutes(2)); // the fix changed it
        var patched = VpuRemix.PatchSource(vpx) == PinemhiTable.BackupPath(vpx);
        PinemhiTable.Remove(vpx);
        results.Add(
            (
                patched && File.ReadAllBytes(fix).SequenceEqual(unfixed),
                "PINemHi panel: a DMD fix made over it keeps a copy without the panel once it's removed"
            )
        );
        File.Delete(fix);

        // A file whose hash doesn't come out is left alone.
        var bad = Path.Combine(dir, "bad.vpx");
        Table(bad, Script, dmd);
        using (var root = OpenMcdf.RootStorage.Open(bad, FileMode.Open, FileAccess.ReadWrite))
        {
            using var s = root.OpenStorage("GameStg").OpenStream("MAC");
            s.Write(new byte[16]);
            s.Flush();
            root.Flush();
        }
        var before = File.ReadAllBytes(bad);
        var refused = false;
        try
        {
            PinemhiTable.Add(bad);
        }
        catch (InvalidDataException)
        {
            refused = true;
        }
        results.Add(
            (
                refused && File.ReadAllBytes(bad).SequenceEqual(before),
                "PINemHi panel: a table whose hash can't be reproduced isn't changed"
            )
        );

        string? Why(string script, params byte[][] items)
        {
            var path = Path.Combine(dir, "why.vpx");
            File.Delete(path);
            Table(path, script, items);
            return PinemhiTable.Blocker(path);
        }
        results.Add(
            (
                Why(Script + "DMD.DMDPixels = Controller.RawDmdPixels\r\n", dmd) != null
                    && Why(Script + "Set F = CreateObject(\"FlexDMD.FlexDMD\")\r\n", dmd) != null
                    && Why(Script, art) != null
                    && Why("Option Explicit\r\n", dmd) != null,
                "PINemHi panel: not for tables drawing their own DMD, without a DMD flasher, or without PinMAME"
            )
        );

        var spec = new PinemhiPanel.Spec(
            @"C:\PINemHi",
            "afm_113b",
            Right: false,
            new(1000, 2000, 7)
        );
        var with = PinemhiPanel.WithScript(Script, spec);
        var right = PinemhiPanel.WithScript(with, spec with { Right = true });
        results.Add(
            (
                with.Contains(".X = -600")
                    && with.Contains(".RotX = -83")
                    && with.Contains(".RotY = 40")
                    && right.Contains(".X = 1600")
                    && right.Contains(".RotY = -40")
                    && with.StartsWith("Option Explicit\r\nVrtmPinemhiStart ")
                    && PinemhiPanel.WithScript(right, null) == Script,
                "PINemHi panel: the script block places it on the chosen side and comes out without a trace"
            )
        );
    }
}
