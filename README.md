# VR Table Manager

**Play virtual pinball without a lot of setup, in VR, on your monitor or on a pinball cabinet.** Pick a table from the 2,000+ in the Virtual Pinball Spreadsheet, click Install, and a few minutes later you're playing it, in your headset if you have one. VR Table Manager downloads the table and its ROM, adds the extras (PuP videos, colour DMDs, remastered sound), keeps everything up to date and launches the table in VR. When you're done, you can pick the next one in a 3D arcade lobby without taking the headset off.

![My Tables: your collection, with updates, add-ons and one-click Play in VR](docs/screenshots/my-tables.jpg)

![The VR lobby: your tables as 3D cabinets, picked from inside the headset](VrLobby/screenshots/screenshot.jpg)

It works with any PC VR headset that has an OpenXR runtime (a Meta Quest through Link, Air Link or Virtual Desktop; a Valve Index, HTC Vive or Pico through SteamVR; Windows Mixed Reality) and the official Visual Pinball X 10.9 VR build (currently in beta). Future Pinball, Pinball FX and Pinball M work too. VPX has to be version 10.9 or later.

## 10.8 tables on VPX 10.9

**Many VR tables were made for VPX 10.8, and some of them have a DMD or backglass that no longer works in 10.9, because VPX changed how flashers and backglass screens show a picture. VR Table Manager offers to patch those tables.** With the patch and the other VR fixes the app applies, most 10.8 tables should work in 10.9.

- After you copy or install tables, the app lists the ones that need the patch for VR play. Tick the ones to patch. **VR PATCH ALL TABLES** on My Tables (in VR mode), or **Setup → Visual Pinball X → CHECK ALL TABLES FOR THE VR PATCH**, lists them for every table.
- When you play a table that needs the patch, the app asks first. Choose **PATCH AND PLAY**, or **PLAY AS IS** to leave the table alone.
- The original table file is kept, and **Undo the VR patch** puts it back.
- Smaller problems, such as a VR room that's switched off or a PuP pack in the wrong folder, are fixed when you play in VR.

See [Fixes made for VR](docs/installing-tables.md#fixes-made-for-vr).

## Features

### Getting tables
- **The whole catalog.** Every VPX and Future Pinball table in the [Virtual Pinball Spreadsheet](https://virtualpinballspreadsheet.github.io/), with its versions, authors and features. Filter by VR-ready, maker, era, type and theme.
- **One-click install.** For VPUniverse, VPForums and the other community sites, the table's page opens in your web browser, where you accept the site's terms. Click Download there and the app picks the file up from your Downloads folder and installs it. GitHub and direct links just download. Installs queue up, and if you close the app mid-download it offers to finish them next time.
- **Already have the file?** **ADD A TABLE FILE…** in My Tables installs a zip, `.vpx` or `.fpt` you already downloaded. The app works out which catalog table it is from the file name and you confirm, so it still gets its ROM, add-ons and updates.
- **Ready to play.** Each table is put in a separate folder, laid out the way VPX 10.9 expects. The app reads the table's script to find the exact ROM it needs and fetches it, Stern's free game code included, along with any parent ROM it depends on.
- **Search.** Search matches the name, maker, author, theme, year or ROM, with words in any order. Typos are fine ("adams famly"), initials work ("afm", "tz", "lotr"), and "90s" or "1992" finds machines from then.
- **A–Z rail** beside the cards, like the one in the VR lobby. Click a letter to jump there.

### Making every table look and sound its best
- **PuP packs:** PinUP Player videos on the backglass and DMD, shown in VR.
- **Colour DMDs:** Serum and Pin2DMD colorizations turn the orange dot-matrix display into full colour.
- **AltSound:** remastered soundtracks that replace the ROM's original sound.
- **Backglasses:** `.directb2s` backglasses from the catalog.
- **VPU Remixes:** mods of a table shared as a `.dif` patch. The app says which remix fits the table you have, makes it from your copy, and can put the original back. See [VPU Remixes](docs/installing-tables.md#vpu-remixes).
- **Rules:** The Pinball Primer's rules and strategy guide, and the table's instruction cards.
- **Custom artwork:** you can swap in a different card picture, lobby playfield, backglass, wheel art, videos and music for any table. See [Custom artwork, videos and sounds](docs/custom-artwork.md).

Add-ons are matched to the table's ROM and installed where VPX's plugins look. They're tracked, so a newer version shows up as an update. Already have a pack? Each add-on menu has **Add a … you already have** for its archive or unpacked folder.

### Staying up to date
- Every time the app starts, it checks for new versions of VR Table Manager, your tables, their add-ons, Visual Pinball X, UEVR and BAM. **SHOW THEM** (or the **Updates** filter) lists the tables with a newer version. Update one, or all of them with one button. Turn update tracking on or off for a linked table in its ⋯ menu; it is on by default.
- Updating a table keeps its ROMs, high scores, settings, favourite star and play history.

### VR, desktop or cabinet
Pick **VR**, **Desktop** or **Cabinet** at the top of **My Tables**, or press Ctrl+1, 2 or 3. **Play** then starts a table that way, and the app remembers your pick. To play one table a different way just once, use its **⋯** menu.

- **VR:** you play in your headset.
- **Desktop:** you play in a window on your monitor.
- **Cabinet:** for a PC built into a pinball cabinet. **Setup → Pinball cabinet** is where you pick a screen for the playfield, backglass, DMD and topper, and tell VPX your screen size and where you stand. A cabinet already set up in VPX needs none of this. The lobby button opens the app's lobby on the cabinet's screens, or Visual Pinball's own table list if you prefer.

### Couch mode
Press **COUCH MODE** on My Tables, or F11, to see your tables full screen with big pictures. Move through Recently played, Favourites, Most played, All tables and your collections, then press Start or Enter to play. It works with a game controller, cabinet buttons, the keyboard or a mouse. Tick **Start in couch mode** to have the app open this way. See [Couch mode](docs/cabinet-buttons.md#couch-mode).

![Couch mode: a row of tables full screen, with Medieval Madness selected and Play below](docs/screenshots/couch-mode.jpg)

### Controllers and cabinet buttons
You can use the whole app without a mouse. The flipper, magna-save and Start buttons you set up in VPX move around the screens and menus, and so does a game controller such as an Xbox or PlayStation pad. See [Moving around the manager](docs/cabinet-buttons.md#moving-around-the-manager).

### Playing in VR
- **Play in VR** launches the table in your headset. The app hides while you play and comes back when you quit.
- **The VR lobby.** Your tables are shown as 3D pinball cabinets in an arcade. It runs in your headset, in a window on your desktop, or on a pinball cabinet's screens. The VR cabinet that comes with the table is used when there is one. Otherwise a generic cabinet with the table's art is used. Playfields move with their lobby videos, and the selected one plays a bit of its music. Pull the trigger to play. When you quit, you're back in the lobby on the same table. It works with your cabinet's buttons and DOF effects, or a game controller. See [The VR lobby](docs/vr-lobby.md).
- **Passthrough.** With a Quest running Virtual Desktop, you can see the lobby's cabinets in your real room. With its VDXR runtime, you now also leave the lobby by holding the **left grip and Menu**, not Menu on its own. See [Passthrough](docs/vr-lobby.md#passthrough).
- **Lobby media in one go.** **GET LOBBY MEDIA** fetches playfield videos, loading videos, music and wheel art for every table shown, from the community media packs and the catalog.
- **Favourites, play history and high scores**, shared between the app and the lobby. Grand champion scores are read from each table's saved memory.
- **Online leaderboards.** Optionally send your scores to [PINemHi](https://www.pinemhi.com/) and see its boards in the lobby and beside the table. See [Online leaderboards](docs/leaderboards.md).
- **Collections.** Group tables any way you like ("Party night", "Learning the rules"), or save a search as a smart collection that keeps itself up to date. Ready-made ones include Never played, New this month and Forgotten favourites. They're filters in the VR lobby too.
- **Pinball FX and Pinball M** launch in VR through UEVR, with pinball-tuned VR settings. See [Pinball FX and Pinball M](docs/pinball-fx-and-pinball-m.md).

### Setup
- Setup is grouped into **VPX**, **General**, **Future Pinball**, and **Other**. VPX installation, controls and VR graphics stay together; shared headset and app settings are under General; Future Pinball has separate setup and controls pages.
- Installs the official VPX VR build, checks your OpenXR runtime (for example Meta Quest Link, Virtual Desktop, SteamVR or Windows Mixed Reality), and sets the refresh rate, spacewarp and graphics quality. If you would rather set up VPX by hand, switch the VR graphics off and VR play uses the settings in your VPinballX.ini.
- Future Pinball runs through BAM, and Setup can install both. Set the desktop resolution and table view in Future Pinball itself. See [Future Pinball](docs/future-pinball.md).
- **FIT VR TO ME** puts every table at the same height and at real size, so you don't have to adjust each one in the headset.
- Set VPX keys and buttons on **VPX → VPX controls**; Future Pinball's device-specific buttons and analog controls are on **Future Pinball → Controls**. Xbox and DualSense profile defaults come from the supplied setup guides; Virtual Desktop gamepad support is configured separately.
- Your `VPinballX.ini` isn't changed. Separate VR, desktop and cabinet settings are applied on top of it. See [VPX settings for VR and desktop play](docs/vpx-settings.md).
- Copies the tables of another VPX install (with their ROMs, NVRAM, AltSound, AltColor, PuP packs and shared music) into the per-table layout, leaving the other install alone.
- When a table crashes or closes early, **Setup → Maintenance** shows what VPX's log says about it. It can also show this in a window each time, if you turn that on.
- Shows what's using your disk space, sets render scale per table, clears caches, and backs up your settings and play history.

## Screenshots

| | |
|---|---|
| ![Table cards with PUP, COLOUR DMD, ALTSOUND and RULES menus, and the PUP menu open](docs/screenshots/table-cards.jpg) | ![Get Tables: the whole Virtual Pinball Spreadsheet catalog](docs/screenshots/get-tables.jpg) |
| **Add-ons and rules** on every table card, with Play and a ⋯ menu | **Get Tables:** 2,000+ tables, filtered to what works in VR |
| ![A table's versions, authors and features, each with Install](docs/screenshots/table-versions.jpg) | ![Setup: installing Visual Pinball X, your table folders and the layered VPX settings](docs/screenshots/setup.jpg) |
| **Every version** of a table, with one-click Install | **Setup:** installing VPX, your table folders, and the VR, desktop and cabinet settings that go on top of VPinballX.ini |

| | |
|---|---|
| ![Attack from Mars in the VR lobby](VrLobby/screenshots/screenshot-afm.jpg) | ![Total Nuclear Annihilation in the VR lobby](VrLobby/screenshots/screenshot-tna.jpg) |
| **The VR lobby:** tables in their cabinets, with high scores shown above | The arcade room, with a wheel at your feet to jump between makers or letters |

## Getting started

1. Download the latest `VrTableManager-<version>-win-x64.zip` from [Releases](https://github.com/mikebm/VRTableManager/releases), unzip it anywhere and run `VrTableManager.exe`.
2. On **Setup**, install Visual Pinball X with one click, and make sure your headset's OpenXR runtime is active (Meta Quest Link or Virtual Desktop for a Quest, SteamVR for most other headsets).
3. On **Get Tables**, pick a VR-ready table and click **Install**. Its page opens in your browser: sign in if it asks, accept the site's terms and click Download. The app does the rest.
4. Put your headset on and hit **Play in VR**, or **Launch VR Lobby** to browse your collection from inside the headset. No headset? Pick **Desktop** or **Cabinet** at the top of My Tables and play on your monitor or cabinet screens instead.

You need Windows 10 or 11 (64-bit) and a web browser. There's nothing else to install: the VR lobby is in the zip, ready to run. [Installing tables and add-ons](docs/installing-tables.md) has more detail.

## Guides

- [Installing tables and add-ons](docs/installing-tables.md): installing, VPU Remixes, ROMs, PuP packs, colour DMDs, AltSound and backglasses, and where each one goes
- [The VR lobby](docs/vr-lobby.md): the 3D arcade table picker for a headset, a desktop window or a pinball cabinet: controls, getting around, cabinets, videos and music
- [Online leaderboards (PINemHi)](docs/leaderboards.md): sending your scores to pinemhi.com, leaderboards in the lobby and beside the table
- [Custom artwork, videos and sounds](docs/custom-artwork.md): changing the pictures, videos and music for any table
- [Future Pinball](docs/future-pinball.md): installing it with BAM, controls, PuP packs
- [VPX settings for VR and desktop play](docs/vpx-settings.md): VPinballX.ini, VR and desktop settings, FIT VR TO ME and controls
- [Cabinet buttons and game controllers](docs/cabinet-buttons.md): PinOne, Pinscape, Xbox and PlayStation controllers in the lobby and the app, couch mode, and DOF
- [Pinball FX and Pinball M](docs/pinball-fx-and-pinball-m.md): playing them in VR through UEVR
- [Launching a table from the command line](docs/command-line.md): `VrTableManager.exe --play`, for shortcuts and other front ends

Want to build it yourself or help out? See [DEVELOPING.md](DEVELOPING.md).

## Credits

- Table data from the [Virtual Pinball Spreadsheet](https://virtualpinballspreadsheet.github.io/).
- High scores are read with maps from the [Pinball Memory Maps](https://github.com/tomlogic/pinball-memory-maps) project. This program makes use of content from the Pinball Memory Maps project, available under the [Open Database License (ODbL) v1.0](http://opendatacommons.org/licenses/odbl/1.0/).
- Rules and strategy pages from [The Pinball Primer](https://pinballprimer.github.io/).

## License

VR Table Manager is released under the [MIT License](LICENSE). The libraries, fonts and data it uses have separate licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
