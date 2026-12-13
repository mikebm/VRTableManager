# Pinball FX and Pinball M

Zen's Pinball FX and Pinball M (now sold as Pinball FX Midnight) aren't VR games, but [UEVR](https://github.com/praydog/UEVR) can put them in your headset. VR Table Manager sets that up and launches them for you. Future Pinball has a separate Setup section and plays in VR through BAM.

## Setting it up

1. Install Pinball FX or Pinball M from Steam or Epic. The app finds them by itself, and each shows up in My Tables as one entry.
2. Download UEVR and unzip it somewhere. **Setup → Pinball FX & M → UEVR DOWNLOAD PAGE** takes you there.
3. On the same page, point **Folder containing UEVRInjector.exe** at that folder.

That's all you need. If you have a community UEVR profile for the game, **IMPORT PROFILE** installs it.

## Playing

**Play in VR** launches the game through Steam or Epic, waits for it to finish loading, then starts UEVR's injector, and closes the injector when you quit. **Desktop** launches the game without UEVR. You pick the table inside the game, since Pinball FX can't be told which table to open.

A couple of things to know:

- **Use a gamepad.** Players report crashes with VR controllers in Pinball FX under UEVR, so the app turns the Quest controllers off for the game.
- **Use OpenXR.** Players recommend it for these games. **VR runtime** on Setup sets it for UEVR before each VR launch, once UEVR's injector has been run on this PC. With SteamVR in use, the app starts it first, and closes it afterwards if you leave that option on.

## The camera

The game flies its camera about, which in a headset moves the whole room and the menus with it. With **Stop the game's camera flying about** ticked (the default), the app installs a small script, `vrtm_camera.lua`, in the game's UEVR profile. It should hold the view still and level, and lets you place yourself. None of this has been tried on a headset yet. Other scripts in the profile are left alone, and an edited copy of this one is kept as `vrtm_camera.lua.bak`.

Hold **Back** on a gamepad and press:

| Button | Number pad | What it does |
|---|---|---|
| D-pad up / down | 8 / 2 | Raise / lower yourself |
| D-pad left / right | 4 / 6 | Turn |
| LB / RB | 3 / 9 | Move back / forward |
| X | 5 | Recenter on where your head is facing |
| B | 0 | Undo your height, turn and move |
| Y | 7 | Change the camera: cuts, locked, off |

- **Cuts** holds the view while the game's camera moves, then jumps to where it stops.
- **Locked** holds the view it has.
- **Off** is the game's own camera. Your height, turn and move don't apply.

While Back is held, those buttons should not reach the game.

### Your position is remembered

Each game keeps its own camera setting, height, turn and forward offset, used for all its tables. The script writes each change to UEVR's log, and the app reads it when the game exits, or before the next launch if it missed that. **Setup → Pinball FX & M** shows them for each game, where you can edit them or press **RESET POSITION**. Height and forward are in game units (about a centimetre), turn in degrees.

### Number pad (experimental)

Off unless you tick **Also place myself with the number pad**. It works without holding anything, with Num Lock on. A cabinet board in keyboard mode sends keys, so a button set to keypad 5 (VPX's **Align VR view**) should recenter here too. Boards in joystick mode aren't Xbox-style controllers, so their buttons should not count as the gamepad ones above.

UEVR 1.05 gives scripts no key presses, so the script asks the game which keys are down. That should work during play, but it may not in menus, the game also sees the keys, and looking inside the game this way may make it less stable. Untick it if the game misbehaves.

### Per-table positions

There aren't any. UEVR 1.05 gives a script no way to ask which table is loaded. It could only be found by searching the game's internal objects, and which of them names the table isn't known. That search is also what the startup crash below is in.

## The DMD and backglass (experimental)

Tick **Show the DMD and backglass in VR** under **Setup → Pinball FX & M**. It is off by default, and it has not been tried with the game or in a headset yet.

The game has a cabinet mode that draws the DMD and backglass in windows of their own. For a VR launch, the app turns that mode on in the game's `Mods\Cabinet\Settings.ini`, and a plugin (`pfx_panels.dll`, in the game's UEVR profile) copies the two windows onto the screen UEVR shows menus on: the backglass at the top, the DMD under it.

Your own `Settings.ini`, including a real cabinet's setup, is kept as `Settings.ini.vrtm-original` and put back when the game exits. If the app was closed first, it is put back at the next launch from the app, or when you untick the option. Until then, starting the game from Steam shows the cabinet windows.

If something doesn't show, UEVR's log (`log.txt` in the profile folder) lists the windows the game opened, on lines starting `VRTM panels:`. `plugins\pfx_panels.ini` in the same folder sets where each panel sits.

## The startup crash

UEVR 1.05 has a bug that crashed Pinball FX a few seconds after injection, about half the time. Before each VR launch the app puts a small plugin, `pfx_fix.dll`, in the game's UEVR profile, which corrects that one step while the game runs. UEVR's own files are not changed. In testing without a headset, the game crashed in 3 of 6 launches without it and in none of 12 with it. A different version of UEVR is left alone, and its log then says so (`VRTM fix:`).

The app keeps UEVR's last few logs in `vrtm-logs` in the game's UEVR profile folder (**OPEN PROFILE FOLDER**), to compare a launch that crashed with one that worked.

## Pinball settings for UEVR

Before each VR launch, from the app or the VR lobby, the app writes a handful of pinball-friendly settings into the game's UEVR profile:

- the table stays level instead of tilting with your head;
- menus stay put in the room, 3.5 m away and sized to be readable;
- the Quest controllers are off for the game, and UEVR's own menu only opens on a long thumbstick press, closed at start;
- UEVR's startup object search runs as usual (an earlier version skipped it to avoid the crash).

Nothing else in the profile changes, and your original profile is backed up the first time. Under **Setup → Pinball FX & M**, each game has **RESET TO PINBALL DEFAULTS** and **RESTORE MY ORIGINAL**. Untick **Apply pinball settings to UEVR before each VR launch** to leave the profile alone completely, and untick **Show the 'before you start' checklist before launching** to skip the checklist.

## Updates

The app checks for new UEVR releases along with everything else, and **Update all** installs them over your UEVR folder. Game profiles live in `%APPDATA%\UnrealVRMod`, so an update doesn't touch them.
