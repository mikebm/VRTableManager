using System.Text.Json;
using System.Text.Json.Serialization;

namespace VrTableManager.Services;

public sealed class AppSettings
{
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public string VpxDir { get; set; } = Path.Combine(Home, "VPinball", "VPinballX");

    /// <summary>
    /// The table folder new tables install (and import) into: Setup's "install here" one. My Tables and the VR lobby
    /// list the tables in it and in <see cref="OtherTablesDirs"/> alike.
    /// </summary>
    public string TablesDir { get; set; } = Path.Combine(Home, "VPinball", "Tables");

    /// <summary>
    /// More folders holding tables (another drive, say, when the first fills up), besides <see cref="TablesDir"/>.
    /// Their tables are listed, played, updated and given add-ons where they are; only new installs go elsewhere.
    /// </summary>
    public List<string> OtherTablesDirs { get; set; } = [];

    /// <summary>Every table folder, the install one first, each once.</summary>
    [JsonIgnore]
    public List<string> AllTablesDirs
    {
        get
        {
            var all = new List<string>();
            foreach (var d in OtherTablesDirs.Prepend(TablesDir))
            {
                if (!string.IsNullOrWhiteSpace(d) && !all.Any(a => SamePath(a, d)))
                {
                    all.Add(d);
                }
            }
            return all;
        }
    }

    /// <summary>
    /// <paramref name="folder"/> is one of the table folders themselves (where loose .vpx files share a folder), not
    /// a table's own folder inside one.
    /// </summary>
    public bool IsTablesRoot(string folder) => AllTablesDirs.Any(d => SamePath(d, folder));

    static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(a).TrimEnd('\\', '/'),
                Path.GetFullPath(b).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase
            );
        }
        catch (Exception e)
            when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Future Pinball install folder (contains BAM\FPLoader.exe). Empty until found.</summary>
    public string FpDir { get; set; } = "";

    /// <summary>PinUPSystem's shared PUPVideos folder for Future Pinball packs.</summary>
    public string FpPupVideosDir { get; set; } = "";

    /// <summary>Run FPLoader elevated (shows a Windows UAC prompt for each launch).</summary>
    public bool FpRunAsAdmin { get; set; }

    /// <summary>Apply TerryRed's recommended Future Pinball desktop/VR settings before each table launch.</summary>
    public bool ApplyFpRecommendedSettings { get; set; } = true;

    /// <summary>Future Pinball controller settings, keyed by device profile and Joypad registry value.</summary>
    public Dictionary<string, Dictionary<string, int>> FuturePinballGamepadBindings { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder containing UEVRInjector.exe (Pinball FX in VR). Empty until found.</summary>
    public string UevrDir { get; set; } = "";

    /// <summary>Play Pinball FX / M with the Quest (VR) controllers.</summary>
    public bool ZenQuestControllers { get; set; } = true;

    /// <summary>VR render resolution for Pinball FX / M, percent; 0 leaves UEVR's own setting.</summary>
    public int ZenVrResolution { get; set; }

    /// <summary>Anti-aliasing in VR: "" (the game's), "off", "fxaa", "taa", "dlaa" or "dlss-…".</summary>
    public string ZenAntiAliasing { get; set; } = "";

    /// <summary>Sharpening in VR: "" (the game's), "0", "0.5", "1" or "1.5".</summary>
    public string ZenSharpening { get; set; } = "";

    /// <summary>Runtime UEVR injects with for Pinball FX / M: "OpenXR", "OpenVR", or "Ask" (leave it to UEVR's own window).</summary>
    public string ZenRuntime { get; set; } = "OpenXR";

    /// <summary>Where the player stands in Pinball FX / M, by engine id (<see cref="ZenCameraStore"/>).</summary>
    public Dictionary<string, ZenCamera> ZenCameras { get; set; } = [];

    /// <summary>Install the diagnostic script that lists what Pinball FX / M has loaded. Off unless it is needed.</summary>
    public bool ZenTableInventory { get; set; }

    /// <summary>Camera positions for single tables, by engine id and the game's table id.</summary>
    public Dictionary<string, Dictionary<int, ZenCamera>> ZenTableCameras { get; set; } = [];

    /// <summary>The view each map's menus are seen from, by engine id and map name.</summary>
    public Dictionary<string, Dictionary<string, ZenSpot>> ZenMenuSpots { get; set; } = [];

    /// <summary>The games' short names for their tables, by engine id and table id, as last logged.</summary>
    public Dictionary<string, Dictionary<int, string>> ZenTableNames { get; set; } = [];

    /// <summary>When a game's per-table positions were last forgotten, so an older log can't bring them back.</summary>
    public Dictionary<string, DateTime> ZenTablesForgotten { get; set; } = [];

    /// <summary>Close SteamVR when Pinball FX / M exits, if this app started it for the launch.</summary>
    public bool CloseSteamVrOnZenExit { get; set; } = true;

    /// <summary>On LAUNCH VR LOBBY, say how lobby videos bring the cabinets to life (while some tables have none).</summary>
    public bool ShowLobbyVideoTip { get; set; } = true;

    /// <summary>Show the "before you start" checklist before Pinball FX / M VR launches.</summary>
    public bool ShowZenReminder { get; set; } = true;

    /// <summary>How many table/ROM downloads run at the same time (1–4); the rest queue.</summary>
    public int MaxParallelDownloads { get; set; } = 2;

    /// <summary>
    /// Once a download is installed, delete the file your browser saved (in your Downloads folder, or wherever you
    /// pointed I SAVED IT). A failed install keeps the file, so you can try again with it.
    /// </summary>
    public bool DeleteDownloadsAfterInstall { get; set; } = true;
    public bool HideAdult { get; set; } = true;

    /// <summary>The order Get Tables starts in: one of the names in its sort list.</summary>
    public string CatalogDefaultSort { get; set; } = "Recently updated";

    /// <summary>
    /// Also install and update to VPX's nightly BGFX builds (built from every change to its master branch) when
    /// they're newer than the newest release. Untested by the VPX team; on by default.
    /// </summary>
    public bool VpxUseNightlyBuilds { get; set; } = true;

    /// <summary>
    /// The VPX build the player picked from the Setup tab's build list (often an older one, when a newer build broke
    /// something). While it's installed, newer builds aren't offered as updates; INSTALL / UPDATE VPX clears it.
    /// </summary>
    public string? VpxKeptBuild { get; set; }

    /// <summary>Where the main window was when the app last closed, so it opens there again. Null until then.</summary>
    public WindowPlacement? MainWindow { get; set; }

    /// <summary>0 = runtime default, otherwise 72/80/90/120.</summary>
    public int VrRefreshRate { get; set; }

    /// <summary>Meta Quest Link's spacewarp before VR launches: "Leave as is", "Off" or "Auto" (<see cref="MetaAsw"/>).</summary>
    public string MetaAswMode { get; set; } = "Leave as is";

    /// <summary>Your height (cm), for the VR lockbar height (<see cref="VrFit"/>). Null until entered.</summary>
    public double? VrPlayerHeightCm { get; set; }

    /// <summary>How VR tables are sized: <see cref="VrFit.SizeReal"/>, <see cref="VrFit.SizeSame"/> or <see cref="VrFit.SizeVpx"/>. Real size until the player picks.</summary>
    public string VrTableSizing { get; set; } = VrFit.SizeReal;

    /// <summary>
    /// The player saved a fit (FIT EVERY TABLE TO ME). Until then VR launches get a real cabinet's values for any not
    /// set; after, an empty value means VPX's own default (<see cref="VrFit.LaunchSettings"/>). RESET TO DEFAULTS clears it.
    /// </summary>
    public bool VrFitSaved { get; set; }

    /// <summary>
    /// Fit VR to me is off: VR launches add nothing for where and how big tables are, and a table's height moved in the
    /// headset isn't kept for that table alone, so VPX places every table exactly as it does without the app
    /// (<see cref="VrFit.LaunchSettings"/>). Turning it on clears the fit's values from the VR settings file.
    /// </summary>
    public bool VrFitByVpx { get; set; }

    /// <summary>The lockbar width every table gets in <see cref="VrFit.SizeSame"/> mode (cm); a WPC table's real one.</summary>
    public double VrSameLockbarWidthCm { get; set; } = 57.1;

    /// <summary>Show and type VR fit lengths in feet and inches.</summary>
    public bool VrUseInches { get; set; }

    /// <summary>Before a VR launch, warn when the active OpenXR runtime is SteamVR (an extra layer for a Quest).</summary>
    public bool WarnSteamVrRuntime { get; set; } = true;

    /// <summary>
    /// Whether VR and desktop table launches apply the manager's VPX settings files and per-launch INI overrides.
    /// Off, VPX loads its own VPinballX.ini without the manager layering a settings file over it.
    /// </summary>
    public bool ApplyVpxSettings { get; set; } = true;

    /// <summary>
    /// VR and desktop play use VPX's built-in PinMAME (plugin) rather than a separately installed VPinMAME, so ROMs,
    /// aliases and Serum files come from each table's own folder.
    /// </summary>
    public bool UseBuiltInPinmame { get; set; } = true;

    /// <summary>
    /// VR and desktop play turn on VPX's PinUP Player plugin, which shows a table's PuP pack (pupvideos\ in its folder)
    /// on the cabinet's backglass and DMD.
    /// </summary>
    public bool UsePupPlugin { get; set; } = true;

    /// <summary>
    /// VR and desktop play turn on VPX's FlexDMD plugin (DMDs drawn by the table script, as many originals do) and its B2S
    /// plugin (the table's .directb2s backglass).
    /// </summary>
    public bool UseDisplayPlugins { get; set; } = true;

    /// <summary>
    /// VR play picks VPX's default backglass display ([PlayerVR] AddBackglass) per table: added for desktop and cabinet
    /// tables, so their PuP pack or .directb2s has somewhere to show; left out for VR tables, which bring their own
    /// backbox and DMD (<see cref="VpxSetup.VrBackglassFor"/>), except a VR table with a blank backglass its PuP pack
    /// draws, where it's added and moved onto the cabinet (<see cref="VrBackglass"/>). Off: VPX's own setting (its
    /// menu, saved globally) decides.
    /// </summary>
    public bool VrAutoBackglass { get; set; } = true;

    /// <summary>
    /// Desktop play turns off VPX's bloom ([Player] ForceBloomOff = 1) for each launch, on top of the player's own
    /// settings (<see cref="VpxIniLayers.Build"/>). Off: VPX's own setting decides. VR play has its own bloom setting
    /// in the VR graphics panel (<see cref="VpxGraphics.Bloom"/>).
    /// </summary>
    public bool DesktopBloomOff { get; set; }

    /// <summary>
    /// VR play uses the VR graphics panel's settings (render scale, AA, reflections…) on top of the player's own
    /// VPinballX.ini. Off: those are left out of every VR launch, so VPX's own graphics settings decide; the panel's
    /// values are kept for turning it back on (<see cref="VpxIniLayers"/>).
    /// </summary>
    public bool UseVrGraphics { get; set; } = true;

    /// <summary>
    /// Where a key set on Setup → Controls is saved (<see cref="VpxKeyMap.Set"/>): the player's own VPinballX.ini (desktop
    /// and VR), or the VR or desktop overrides only.
    /// </summary>
    public ControlsTarget ControlsTarget { get; set; } = ControlsTarget.Everywhere;

    /// <summary>
    /// Tables with a hand-set VR room switch in their script (VRRoom = 0 / 1) get it set for the mode being
    /// played: on in VR, off on the desktop (<see cref="VrRoomSwitch"/>). Off: every table plays as it came.
    /// </summary>
    public bool AutoVrRoom { get; set; } = true;

    /// <summary>
    /// Ask before a VR launch to fix a table's backglass or DMD in its file (<see cref="VrDmdFix"/>). Off: never asked,
    /// and MORE offers the fix instead.
    /// </summary>
    public bool OfferTableFixes { get; set; } = true;

    /// <summary>
    /// PINemHi (pinemhi.com) takes part in launches (<see cref="Pinemhi"/>): for every table with
    /// <see cref="PinemhiAllTables"/>, else those switched on themselves. Off: no table uses it.
    /// </summary>
    public bool PinemhiEnabled { get; set; }

    /// <summary>The folder the player installed PINemHi in.</summary>
    public string PinemhiDir { get; set; } = "";

    /// <summary>Use PINemHi for every table, except those switched off themselves.</summary>
    public bool PinemhiAllTables { get; set; }

    /// <summary>The in-table leaderboard panel in VR: "Left" or "Right" of the table, or "Off".</summary>
    public string PinemhiPanel { get; set; } = "Off";

    /// <summary>
    /// The VR lobby's fallback for attract music: a ROM table you stop on that has no music yet (not generated ahead
    /// of time, <see cref="RomAudioBatch"/>) gets it recorded in the background, one table at a time, and it plays
    /// once it's ready if you're still there. Off: the lobby only plays music that's already there (a sound file, or
    /// music generated by the manager). Its name is from when this was the only way music got recorded.
    /// </summary>
    public bool LobbyRecordsRomAudio { get; set; } = true;

    /// <summary>
    /// How many seconds of a table's attract music the VR lobby plays, and how long a clip recorded from a ROM is
    /// (<see cref="RomAudio.MinSeconds"/>–<see cref="RomAudio.MaxSeconds"/>; read through <see cref="AttractSeconds"/>).
    /// Settings from before it existed get the default, the 10 s the lobby always played.
    /// </summary>
    public int AttractMusicSeconds { get; set; } = RomAudio.DefaultSeconds;

    /// <summary><see cref="AttractMusicSeconds"/>, kept in range whatever the file says.</summary>
    [JsonIgnore]
    public int AttractSeconds => RomAudio.ClampSeconds(AttractMusicSeconds);

    /// <summary>
    /// Cabinets in view play their table's lobby video on the playfield (medias\lobby-video), with its depth map. Off:
    /// still playfields, and the lobby never reads the videos or builds depth maps (weaker PCs, slow drives, testing).
    /// </summary>
    public bool LobbyPlayfieldVideos { get; set; } = true;

    /// <summary>
    /// The VR lobby's cabinets in view show their tables' own 3D toys (ramps, plastics, toys) on the playfield, the lobby
    /// video lying flat under them, and no playfield gets parallax depth (Setup offers one or the other). On by
    /// default. A table's toys can be a million vertices and more, so tables over the lobby's budget are left without,
    /// and older tables' toys, lit by VPX at play time, can look flat.
    /// </summary>
    public bool LobbyTableToys { get; set; } = true;

    /// <summary>
    /// Most the VR lobby's saved 3D toys may take on disk, in GB (<see cref="Lobby.ToyFiles"/>); 0, the default, is no
    /// limit. Over it, the tables used longest ago are dropped and read again from their table when next picked.
    /// </summary>
    public int LobbyToyCacheGb { get; set; }

    /// <summary>On LAUNCH VR LOBBY, offer PREPARE TABLES while many tables haven't been read for the lobby yet.</summary>
    public bool AskToPrepareLobbyTables { get; set; } = true;

    /// <summary>
    /// The <see cref="Lobby.CabinetFiles.Version"/> the offer to prepare tables was last made for. An update that
    /// reads tables differently asks once more, even after "don't ask again".
    /// </summary>
    public int LobbyPrepareAskedVersion { get; set; }

    /// <summary>
    /// After you pick a table, the VR lobby stays in the headset on a loading screen until the table takes the
    /// headset over (or fails, and says why). Off: the lobby closes at once, as before, and the headset shows
    /// an empty view while the table loads. For OpenXR runtimes that won't hand the headset from one app to another.
    /// </summary>
    public bool LobbyWaitsForTable { get; set; } = true;

    /// <summary>
    /// With <see cref="LobbyWaitsForTable"/>: the VR lobby keeps running, hidden, while you play, and takes the
    /// headset straight back when the table closes instead of starting up again. Off: it closes once the table
    /// has the headset, and the manager starts it again afterwards.
    /// </summary>
    public bool LobbyStaysOpen { get; set; } = true;

    /// <summary>
    /// From versions that had a "this is a pinball cabinet" box. Not shown any more: it only starts someone who
    /// ticked it in cabinet play, and copies their desktop settings into the cabinet file once
    /// (<see cref="VpxSetup.SeedCabinetIni"/>).
    /// </summary>
    public bool LobbyCabinetMode { get; set; }

    /// <summary>The play mode last picked on My Tables. Null until one is picked.</summary>
    public PlayMode? LastPlayMode { get; set; }

    /// <summary>
    /// The mode tables are played in: the last one picked, else VR (cabinet play for someone who had ticked the old
    /// cabinet box).
    /// </summary>
    [JsonIgnore]
    public PlayMode CurrentPlayMode =>
        LastPlayMode ?? (LobbyCabinetMode ? PlayMode.Cabinet : PlayMode.Vr);

    /// <summary>In cabinet play, the lobby button opens VPX's own frontend instead of this app's lobby.</summary>
    public bool CabinetUsesVpxFrontend { get; set; }

    /// <summary>The manager opens straight into couch mode (full screen, for a controller).</summary>
    public bool StartInCouchMode { get; set; }

    /// <summary>
    /// How far the cabinet lobby turns its picture clockwise (0, 90 or 270), for a playfield screen that Windows
    /// treats as landscape but that stands upright in the cabinet. Null: by the screen's shape
    /// (<see cref="Lobby.CabinetLobby.Turn"/>).
    /// </summary>
    public int? LobbyCabinetTurn { get; set; }

    /// <summary>
    /// The turn as older versions saved it. They saved 0 whether or not it was picked, so only a quarter turn here
    /// is taken as the player's choice.
    /// </summary>
    public int LobbyCabinetRotation { get; set; }

    /// <summary>
    /// How far the table manager is turned clockwise (0, 90 or 270), for a screen that stands sideways while
    /// Windows shows it as landscape. Couch mode has <see cref="CouchScreenTurn"/>, the lobby
    /// <see cref="LobbyCabinetTurn"/>.
    /// </summary>
    public int ScreenTurn { get; set; }

    /// <summary>The same as <see cref="ScreenTurn"/>, for couch mode.</summary>
    public int CouchScreenTurn { get; set; }

    /// <summary>
    /// The buttons set up in VPX (flippers, magna-save, Start…) also move around the manager and open its menus, from
    /// a keyboard or a game controller (<c>ButtonNavigator</c>).
    /// </summary>
    public bool ButtonNavigation { get; set; } = true;

    /// <summary>The cabinet lobby's playfield screen (<see cref="Lobby.CabinetLobby.Key"/>); empty is the primary one.</summary>
    public string LobbyPlayfieldScreen { get; set; } = "";

    /// <summary>
    /// The cabinet lobby's backbox screen: empty picks one (<see cref="Lobby.CabinetLobby.Backbox"/>),
    /// <see cref="Lobby.CabinetLobby.Off"/> leaves it alone.
    /// </summary>
    public string LobbyBackboxScreen { get; set; } = "";

    /// <summary>
    /// With <see cref="LobbyWaitsForTable"/>: the loading screen plays the table's loading video (<see cref="LoadingVideo"/>),
    /// or the one for every table, on a big screen with its sound. Off: only the table and its lamps.
    /// </summary>
    public bool LobbyLoadingVideos { get; set; } = true;

    /// <summary>
    /// The VR lobby drives the cabinet's feedback through the player's DirectOutput (DOF) as PinUP Popper's menu does
    /// (<see cref="Lobby.LobbyDof"/>): flippers, Start and the rest fire the effects set up for "pinupmenu" in the DOF
    /// Config Tool. Off by default: DOF holds the output boards while the lobby runs (it lets go before a table starts).
    /// </summary>
    public bool LobbyDof { get; set; }

    /// <summary>
    /// Which DOF effects the VR lobby fires (<see cref="Lobby.LobbyDof.Effects"/>): "popper" for PinUP Popper's menu
    /// (the "pinupmenu" table in the DOF Config Tool), "basic" for the DOF test table's flippers, slingshots and so on
    /// ("dof_test"), which work without setting anything up, or "auto" (the default): Popper's menu when the
    /// player's config sets it up, otherwise basic.
    /// </summary>
    public string LobbyDofEffects { get; set; } = "auto";

    /// <summary>
    /// How big the VR lobby's cabinets are, in percent of a real machine (75–125, see <see cref="Lobby.LobbyLayout"/>).
    /// A bigger cabinet keeps the same gap to its neighbours, so the ring grows with it.
    /// </summary>
    public int LobbyCabinetScalePercent { get; set; } = Lobby.LobbyLayout.DefaultScalePercent;

    /// <summary>
    /// How many cabinets stand in the VR lobby's ring, the selected one included (odd, 5–21). Fewer than fit at the
    /// default spacing may show when big cabinets would otherwise reach the wall (<see cref="Lobby.LobbyLayout.Ring"/>).
    /// </summary>
    public int LobbyCabinetCount { get; set; } = Lobby.LobbyLayout.DefaultCount;

    /// <summary>
    /// Every table stands in the VR lobby on the generic cabinet, wearing its own playfield and backglass, instead of
    /// the VR cabinet built into its file (some look poor out of their table). Off: a table's own cabinet when it has one.
    /// </summary>
    public bool LobbyGenericCabinets { get; set; }

    /// <summary>
    /// The background colour of the VR lobby in passthrough, as "#RRGGBB". The headset software swaps it for the
    /// camera view (Virtual Desktop's colour-keyed passthrough), so it has to match the colour set there.
    /// </summary>
    public string LobbyPassthroughColour { get; set; } = Lobby.PassthroughColours.Default;

    /// <summary>Show table details and high scores below the selected table's title in the VR lobby.</summary>
    public bool LobbyShowTableDetails { get; set; } = true;

    /// <summary>Tables (by path) shown on the generic cabinet in the VR lobby even when the rest use their own (My Tables).</summary>
    public List<string> LobbyGenericCabinetTables { get; set; } = [];

    public bool IsGenericCabinetTable(string tablePath) =>
        LobbyGenericCabinetTables.Contains(tablePath, StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds or removes a table from <see cref="LobbyGenericCabinetTables"/>.</summary>
    public void SetGenericCabinetTable(string tablePath, bool generic)
    {
        LobbyGenericCabinetTables.RemoveAll(p =>
            string.Equals(p, tablePath, StringComparison.OrdinalIgnoreCase)
        );
        if (generic)
        {
            LobbyGenericCabinetTables.Add(tablePath);
        }
    }

    /// <summary>How big the cards in My Tables are: "Large", "Medium", "Small" or "Text" (no pictures).</summary>
    public string CardSize { get; set; } = "Large";

    /// <summary>
    /// The My Tables Collection filter's last choice, so it's still chosen when the app starts again: its kind ("Mine",
    /// "Ready" or "Saved"; empty for Any collection) and <see cref="LibraryCollection"/>, its name. Collections have no
    /// ID of their own, only a name; one that's gone by then (deleted, or renamed in another manager window) falls back
    /// to Any collection.
    /// </summary>
    public string LibraryCollectionKind { get; set; } = "";

    /// <summary>The name of the collection in <see cref="LibraryCollectionKind"/>; empty for Any collection.</summary>
    public string LibraryCollection { get; set; } = "";

    /// <summary>
    /// My Tables' last choice of All / Favourites / Updates / Most played / Recently played / Linked / Not linked, so it's still
    /// chosen when the app starts again. One the app no longer offers falls back to All.
    /// </summary>
    public string LibraryFilter { get; set; } = "All";

    /// <summary>The Setup section that was showing last ("vpx", "headset", …), so Setup opens there again.</summary>
    public string SetupSection { get; set; } = "vpx";

    /// <summary>Tables (by path) whose PuP DMD fix (<see cref="VrDmdFix"/>) the user said not to ask about again.</summary>
    public List<string> DmdFixDeclined { get; set; } = [];

    /// <summary>Tables (by path) the user said to stop warning about a missing ROM for (e.g. they use a different ROM set).</summary>
    public List<string> MissingRomIgnored { get; set; } = [];

    /// <summary>A table was copied to a new path: the choices made for it go along.</summary>
    public void MoveTablePaths(string from, string to)
    {
        foreach (var list in new[] { LobbyGenericCabinetTables, DmdFixDeclined, MissingRomIgnored })
        {
            var i = list.FindIndex(p => string.Equals(p, from, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                list[i] = to;
            }
        }
    }

    /// <summary>
    /// For tracking a problem down: after a VPX table crashes or closes within seconds, a window shows what VPX
    /// logged. Off, My Tables says in one line that it stopped. (A new name, so it starts off for everyone:
    /// older versions saved theirs as on whether or not it was picked.)
    /// </summary>
    public bool ShowVpxExitSummary { get; set; }

    /// <summary>Restore this window after a table exits so you can pick the next one.</summary>
    public bool ReturnAfterPlay { get; set; } = true;

    /// <summary>A VR Table Manager release the user chose to skip: not offered at startup (Setup still shows it).</summary>
    public string SkippedAppVersion { get; set; } = "";

    /// <summary>Path of VrTableManager.exe, recorded at startup so the VR lobby can launch tables through it.</summary>
    public string ManagerExe { get; set; } = "";

    /// <summary>Where this instance was loaded from (tests and the lobby can point at another settings.json).</summary>
    [JsonIgnore]
    public string? SourcePath { get; private set; }

    public static string DataDir
    {
        get
        {
            // VRTM_DATA_DIR (for testing): a whole other set of settings, stats and caches, e.g. a big fake library.
            var dir = Environment.GetEnvironmentVariable("VRTM_DATA_DIR") is { Length: > 0 } other
                ? Path.GetFullPath(other) // the app and the lobby it starts agree, whatever their working folder
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "VrTableManager"
                );
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>
    /// For big downloaded programs: Local, not Roaming (a 250 MB program shouldn't travel with a roaming Windows
    /// profile). Not moved by VRTM_DATA_DIR.
    /// </summary>
    public static string LocalDataDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VrTableManager"
        );

    /// <summary>The Godot editor the VR lobby runs in.</summary>
    public static string GodotDir => Path.Combine(LocalDataDir, "godot");

    /// <summary>Pictures fetched from the web, shared by the manager and the VR lobby.</summary>
    public static string ArtworkCacheDir => Path.Combine(DataDir, "img-cache");

    public static string ErrorLogPath => Path.Combine(DataDir, "errors.log");

    public static string DefaultPath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load() => LoadFrom(DefaultPath);

    /// <summary>
    /// settings.json was there but couldn't be read (in use, no access), so these are defaults: <see cref="Save"/>
    /// leaves the file alone rather than write defaults over every setting. A later load that reads it clears it
    /// (copy the loaded value across when reloading into an existing instance).
    /// </summary>
    [JsonIgnore]
    public bool Unreadable { get; set; }

    public static AppSettings LoadFrom(string path)
    {
        var s = new AppSettings();
        string? text = null;
        try
        {
            // Shared with the VR lobby and the --play launcher; read while another one saves it.
            text = PlayStats.ReadShared(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            s.Unreadable = true;
        }
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                s = JsonSerializer.Deserialize<AppSettings>(text) ?? s;
            }
            catch (JsonException)
            {
                // Corrupt settings: fall back to defaults, keeping the file beside them so nothing is lost for good.
                try
                {
                    File.Copy(path, path + ".bad", overwrite: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    s.Unreadable = true;
                }
            }
        }
        s.SourcePath = path;
        return s;
    }

    /// <summary>Written beside the file and swapped in, so a crash or power cut mid-save leaves the old settings whole.</summary>
    public void Save()
    {
        if (Unreadable)
        {
            return;
        }

        SafeFile.WriteAllText(
            SourcePath ?? DefaultPath,
            JsonSerializer.Serialize(this, JsonDefaults.Indented)
        );
    }
}

/// <summary>
/// A window's normal (not maximized) spot: top-left corner in screen pixels, size in the window's own units, and
/// whether it was maximized over it.
/// </summary>
public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}
