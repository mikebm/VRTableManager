# The VR lobby

The lobby is where you pick a table from your collection shown as pinball cabinets in an arcade, each with its playfield and backglass. It's called the VR lobby because it was made for the headset, but it runs three ways:

- **In a headset:** the cabinets stand around you and the one you've picked moves in front of you under a spotlight. Pull the trigger to play it, and you never take the headset off.
- **In a window on your desktop:** the same arcade on your monitor, with keyboard or game controller controls. It opens this way when no headset is running.
- **On a pinball cabinet:** the cabinets stand upright on the playfield screen, with the backglass on the backbox screen. See [On a pinball cabinet](#on-a-pinball-cabinet).

When you quit a table, you're back in the lobby on the same table.

Start it with **LAUNCH VR LOBBY** on My Tables. With **Cabinet** picked at the top of My Tables, the button says **LAUNCH CABINET LOBBY** instead. The controls below name the VR controller buttons; the keyboard column does the same on the desktop.

## On a pinball cabinet

The lobby also runs on a virtual pinball cabinet, with no headset: the cabinets stand upright on the playfield screen, and the backbox screen shows the picked table's backglass (your own picture, the table's `.directb2s`, the table file's, or the catalog's; failing those, its logo or title). You browse and play with the cabinet's buttons.

Pick **Cabinet** at the top of My Tables, or press Ctrl+3. Then:

- **LAUNCH CABINET LOBBY** opens the lobby on the cabinet's screens, and each card says **PLAY ON CABINET**. Pick **VR** (Ctrl+1) for the lobby in your headset.
- **Playfield screen** and **Backbox screen**, under **Lobby screens**, are picked for you (the main screen, and the largest other one). Change them if that's wrong.
- **Turn the picture** is **Automatic**: a playfield screen that Windows shows as landscape gets a quarter turn counterclockwise, and a portrait one none. Pick a turn yourself if the lobby lies on its side or upside down.
- **The lobby button opens** VR Table Manager's lobby, or Visual Pinball's own frontend. The frontend is VPX's table list, in newer versions of VPX. It lists your table folders and uses the [cabinet settings](vpx-settings.md). With the app's VPX settings turned off, it starts with VPX's own settings and your folders aren't added. Tables started there don't get what the app does at launch, so plays and scores aren't recorded; PuP packs are put on their desktop layout first. The lobby screen settings don't apply to it.
- **CREATE DESKTOP SHORTCUTS** makes one shortcut for the cabinet and one for VR. Put the cabinet one in your Startup folder (Win+R, `shell:startup`) to boot into the lobby.

A table you pick plays the way VPX is set up for your cabinet, using the backglass that comes with the table. The app doesn't set your screens. Changes you make in VPX's menu are kept in the [cabinet settings](vpx-settings.md). The lobby stays open behind it and is back when the table closes. If a table never comes to the front, the lobby minimizes itself after 30 seconds. Should it ever be left waiting with no table on screen, press Exit.

## Controls


| VR controllers (Quest button names; other controllers use the matching buttons) | Keyboard | What it does |
|---|---|---|
| Stick left / right (either hand) | ← → | Previous / next table. Hold to keep going; it speeds up after a second. |
| Stick up / down (either hand) | ↑ ↓, Page Up / Page Down | Previous / next letter (or maker, or decade) |
| Point at a cabinet | | Picks it |
| Point at a letter on the rail, then trigger | Type the letter | Jumps to that letter |
| Trigger or A | Enter | Plays the table |
| Y | Ctrl+R or ? | A random table |
| B | Tab | Next filter |
| Right grip | F | Favourite / unfavourite (a ★ shows over the cabinet) |
| Click the left stick | Ctrl+L | The next [high scores](leaderboards.md), with PINemHi on |
| Hold left grip, left stick up / down | + / − | Raise / lower yourself |
| Hold left grip, click left stick | Home | Reset your height |
| Hold left grip, press Y | Ctrl+P | [Passthrough](#passthrough) on or off |
| Click the right stick, or tap Menu | Backspace | Open or close the [table list](#the-table-list) |
| Hold Menu for a second. **With Virtual Desktop (VDXR), hold the left grip and Menu.** | Esc (with the table list up, it closes the list first) | Leave the lobby |

**Leaving the lobby has changed if you use Virtual Desktop with its VDXR runtime.** Holding Menu on its own no longer leaves, because Virtual Desktop uses that to open its menu. Hold the **left grip** and **Menu** together for a second. A tap of Menu still opens the table list. With Quest Link, Air Link and SteamVR, holding Menu still leaves, including when Virtual Desktop runs through SteamVR. The keyboard, cabinet buttons and game controllers haven't changed.

You can also use your cabinet's flipper buttons or a game controller. See [Cabinet buttons and game controllers](cabinet-buttons.md).

## The table list

A list of your tables, shown over the ring, if you'd rather read names than turn through cabinets. Each installed table has a row, so two versions of one game are both there, told apart by their version or file name.

Open it by clicking the right stick or tapping Menu (on a cabinet, tap Exit; on a keyboard, Backspace). The same again closes it. While it's up:

- Flippers, or the stick up and down, move a row at a time. Hold to keep going.
- Magna-saves, or the stick left and right, jump a letter.
- Start or the trigger plays the highlighted table.
- The filter button changes what's listed; the filter's name is at the top.

It's closed each time you launch the lobby.

## Getting around a big collection


Say you want the M tables in a 100-table collection:

- Point the right-hand laser at **M** on the rail at your knees and pull the trigger. That's the quickest.
- Or push the stick down to jump a letter at a time. Hold it and the jumps speed up, so # to M takes about two seconds. A big letter flashes so you know where you are.
- On the keyboard, just press **M**.

Empty letters are greyed out and skipped. Tables starting with "The" go under their second word, so The Getaway is under G.

## Filters

Press **B** (Tab on the keyboard) to go through them: All, VPX, Future Pinball, Pinball FX, Pinball M, Recently played, Most played, Favourites, Manufacturer and Decade. After those come your collections and smart collections from VR Table Manager.

- **Manufacturer** and **Decade** group the tables, and the rail shows Bally, Gottlieb, Stern… or 1970s, 1980s… instead of letters.
- **Recently played** is the last 30 tables you launched. **Most played** is your top 30.
- **Pinball FX** and **Pinball M** each show up as one cabinet when the game's installed. You pick the table inside the game.
- Collections you add or change in VR Table Manager show up in the lobby while it's open.
- An empty filter tells you why, like "No plays counted yet".

Favourites, play counts and play time are shared with VR Table Manager. Star a table in one and it's starred in the other.

## The cabinets

A VR-ready table usually comes with a VR cabinet built into the file, with the side art, backbox, lockdown bar, legs and coin door. The lobby shows the table in that cabinet. Tables without one (desktop-only tables, Future Pinball, Pinball FX and M) are shown on a generic cabinet with the table's art on it: cabinet art, side walls, back panel and backglass where the table file has them.

**Setup → VR lobby** has the options:

- **Cabinet style:** the cabinet that comes with the table when there is one, or always the generic cabinet. If the cabinet for just one table looks wrong, its **⋯** menu → **My artwork** → **Use the generic cabinet in the VR lobby** does it for that table alone.
- **Cabinet size:** 100% is a real machine. Smaller cabinets leave you more room.
- **Cabinets in the ring:** the one you've picked and as many either side. More cabinets stand closer together round a bigger ring, and each one costs the headset a little frame rate.

The lobby reads these when it starts.

### Prepare tables

The first time the lobby shows a table, it reads the table's file for its cabinet, playfield and pictures. That takes a few seconds a table, longer on a hard drive, so cabinets can pop in as you turn the ring. **Setup → VR lobby → PREPARE TABLES** reads them all ahead of time, in the background, and you can follow it under Downloads. A big collection on a hard drive can take an hour or more the first time. After that, only new or updated tables need reading. With **3D toys** chosen, it reads each table's toys too (and skips the parallax height maps, which that mode doesn't use), up to the space set for them. If some ROM tables have no music yet, it first asks whether to record that too, afterwards (see [Attract music](#attract-music)).

## Videos and music

- **Playfield videos:** with a lobby video, a cabinet's playfield moves, ramps and all. Every cabinet you can see plays its video, so the ones you turn towards are already moving. Get them from a table's **⋯** menu, or for everything at once with **GET LOBBY MEDIA** on My Tables. Turn them off under **Setup → VR lobby** if your PC or drive struggles.
- **Playfield depth:** **Setup → VR lobby → Playfield depth** picks how the playfield you've picked stands up. See [Parallax or 3D toys](#parallax-or-3d-toys) below.
- **Wheel art:** the game's logo floats over the selected cabinet's title.
- **Music:** when you stop on a table, its music plays from the backbox, for 10 seconds unless you change **Music length** under **Setup → VR lobby → Music**. It comes from the table's media pack or a music file in its folder. A ROM table with neither gets its start-up music recorded from its ROM. See [Attract music](#attract-music) below.

### Parallax or 3D toys

Under **Setup → VR lobby → Playfield depth** you choose one of two ways for the playfield you've picked to stand up. The playfield videos keep playing either way.

- **Parallax:** the lobby video's ramps and toys rise as you move your head, worked out from a height map of the table's file. It works for every table with a lobby video, and the glass stays on.
- **3D toys** (the default): every cabinet in view shows the table's ramps, plastics and toys, taken from its file, standing on its playfield. The lobby video lies flat under them, and those cabinets' glass is off, since some toys stand taller than it. No table gets parallax in this mode. A table whose toys are too heavy (over 1.7 million vertices), or that has none, shows a flat playfield. Toys look best on newer tables with baked lighting (VPW's); older tables' toys can look flat. Ramps, walls and rubbers that a table builds from curves rather than 3D models aren't shown.

The first time a table comes into view its toys are read from its file, which takes a second or two (the one you've picked first, then the others in view, one at a time), so they appear a moment after you arrive. After that they're saved and show at once. **PREPARE TABLES** reads every table's toys ahead of time when 3D toys is chosen. Saved toys can take tens of MB a table. **Space for 3D toys** sets how much they may take, unlimited by default. Over it, the tables you picked longest ago are dropped and read again when you next pick them. **CLEAR SAVED 3D TOYS** deletes them all, as does **Lobby 3D toys** under **Setup → Maintenance → Storage**, and **MORE → My artwork → Clear saved 3D toys** on My Tables deletes one table's.

### Attract music

Recording a ROM's music runs the ROM in real time, about half a minute a table, so it's best done before you put the headset on. Your scores and settings aren't touched. There are four ways in, and they all do the same recording, as one job you can follow and cancel under Downloads:

- **Setup → VR lobby → Music → GENERATE ATTRACT MUSIC** records every ROM table that has no music yet.
- **GET LOBBY MEDIA** on My Tables, and **Get all VR lobby media** in a table's **⋯** menu, record it for the tables still without music once the downloads are done.
- **PREPARE TABLES** asks whether to record the music too, and says how long it would take. It records after the tables are read.
- **LAUNCH VR LOBBY** asks once there are 20 or more tables without music, along with the prepare question. **LAUNCH, DON'T ASK AGAIN** stops it.

Several ROMs are recorded at once, depending on how many processor cores your PC has. Each ROM is recorded once. A ROM that gives no music is skipped from then on, unless you add a ROM file to its table. After you change **Music length**, GENERATE ATTRACT MUSIC records them all again at the new length. The old clips keep playing until then.

**Let the VR lobby record a table's music when it has none yet** is the fallback for tables you haven't recorded. When you stop on one, the lobby records it in the background, one table at a time, and plays it after about half a minute if you're still there. If you move on, it finishes the one it started and keeps it for next time. Turn it off if you only want music that's already there.

[Custom artwork, videos and sounds](custom-artwork.md) explains how to get these and how to change them.

## Starting a table

When you pick a table, the lobby stays in the headset while it loads, showing the table's name and a timer, or its loading video if it has one. If the table fails to start, you're back in the ring with the reason.

While you play, the lobby waits hidden behind the table, so when you quit, it comes back right away on the table you just played.

**Setup → VR lobby → Starting tables** has the switches:

- **Show a loading screen in the VR lobby while a table starts.** Turn it off if tables won't open in VR while the lobby is waiting. Some OpenXR runtimes only allow one VR app at a time.
- **Keep the VR lobby open behind the table, for a quick return.** Turn it off if a big table runs short of graphics memory.
- **Play a loading video on the loading screen**, and a loading video for every table that doesn't have one.

## If your height looks wrong

The lobby puts the floor where your headset's play area says it is. If the cabinets feel too tall or too short, hold the **left grip** and push the **left stick** up or down. It moves about 30 cm a second, up to 60 cm either way, and shows how far you've moved. Hold the left grip and click the left stick to reset it. The lobby remembers your height for next time.

If you start facing the wrong way or inside a cabinet, face where you want and recenter: hold your headset's recenter button (the Oculus button on a Quest), or use VPX's **Align VR view** control (keypad 5, or whatever button you mapped it to). Recentering doesn't change your height.

## If a flipper fires by itself in Virtual Desktop

Some players using Virtual Desktop find that the right flipper sometimes fires on its own. Virtual Desktop's hand tracking can be the cause: when it's on, the headset may read a hand gesture, such as a pinch, as a controller button press.

Turn hand tracking off in Virtual Desktop's settings in the headset, usually in its controller or hands options, before you play. Turn it back on afterwards if you use it in other apps. VR Table Manager can't switch this setting for you, because Virtual Desktop keeps it in the headset app and gives other programs no way to change it.

## Passthrough

Passthrough shows the cabinets in your real room instead of the arcade. It works with Virtual Desktop.

### Turn it on

1. In VR Table Manager, tick **Setup → VR lobby → Passthrough → Start the VR lobby in passthrough**. In the lobby, you can also hold the **left grip** and press **Y** (**Ctrl+P** on the keyboard). The lobby remembers your choice.
2. In Virtual Desktop, turn on colour-keyed passthrough (chroma key).
3. Set Virtual Desktop to the same colour as the lobby. The lobby starts with magenta: red 255, green 0, blue 255.

The lobby hides the arcade and fills the background with that one colour. Virtual Desktop replaces the colour with what the headset cameras see.

Quest Link, Air Link, SteamVR and other runtimes aren't expected to do this, so you would see the solid colour.

### Get a clean picture

You can change Virtual Desktop's settings while you're in the lobby. Hold **Menu** to open its menu.

- **Similarity:** start at about 12%. Raise it if your room has a tint of the key colour. Lower it if parts of the cabinets disappear.
- **Smoothing:** start at 0.
- **Coloured rim:** you may see a thin rim of the colour round cabinets and text. **Dark blue** (red 0, green 0, blue 80) makes it harder to see. Black and navy parts of the cabinets are more likely to disappear with it.

Change the colour under **Setup → VR lobby → Passthrough**. Pick one from the list, or enter red, green and blue values.

Edges look a little more jagged in passthrough, because edge smoothing is turned off to keep the rim small.

This setting only changes the lobby. Virtual Desktop's passthrough setting may still apply to a table you start, so parts of it in that colour could show your room. If that happens, turn passthrough off in Virtual Desktop before you play. On a pinball cabinet's screens, passthrough is always off.

## Cabinet feedback (DOF)

If your cabinet has DOF set up (VPX's DOF plugin or DirectOutput), the lobby can fire its effects as you browse, the same way PinUP Popper's menu does. Turn it on under **Setup → VR lobby → Cabinet feedback (DOF)**. See [Cabinet buttons and game controllers](cabinet-buttons.md#cabinet-feedback-dof) for the details.
