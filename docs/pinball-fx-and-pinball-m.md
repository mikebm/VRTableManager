# Pinball FX and Pinball M

Zen's Pinball FX and Pinball M (now sold as Pinball FX Midnight) aren't VR games, but [UEVR](https://github.com/praydog/UEVR) can put them in your headset. VR Table Manager sets that up and launches them for you. Future Pinball has a separate Setup section and plays in VR through BAM.

**Picture in VR (experimental).** Setup also has VR resolution, anti-aliasing (including DLAA and DLSS on NVIDIA RTX cards) and sharpening for these games. Each is left as the game or UEVR has it until you choose something.

## Setting it up

1. Install Pinball FX or Pinball M from Steam or Epic. The app finds them by itself, and each shows up in My Tables as one entry.
2. Download UEVR and unzip it somewhere. **Setup → Pinball FX & M → UEVR DOWNLOAD PAGE** takes you there.
3. On the same page, point **Folder containing UEVRInjector.exe** at that folder.

That's all you need. If you have a community UEVR profile for the game, **IMPORT PROFILE** installs it.

## Playing

**Play in VR** starts UEVR's injector, launches the game through Steam or Epic, injects once the game has loaded, and closes the injector when you quit. Desktop and cabinet play launch the game without UEVR. You pick the table inside the game, since Pinball FX can't be told which table to open.

A couple of things to know:

- **A gamepad is the safe choice.** Players report crashes with VR controllers in Pinball FX under UEVR, so the app turns the Quest controllers off for the game unless you [turn them on](#quest-controllers-experimental).
- **VR runtime.** **Setup → Pinball FX & M → VR runtime** picks what UEVR uses: **OpenXR** (the default, and what players recommend for these games), **OpenVR (SteamVR)**, or **Choose in UEVR's window each time**. If UEVR has never run on this PC, pick the runtime in its window the first time.
- **SteamVR.** When the game is going to use SteamVR, the app starts it first. It's closed again when the game exits, if the app started it. Untick **Close SteamVR when the game exits** to leave it running.

## Quest controllers (experimental)

Tick **Play with the Quest controllers** under **Setup → Pinball FX & M**, with the pinball settings for UEVR left on. UEVR then passes the controllers to the game as an Xbox gamepad. None of this has been tried in a headset yet. If the game crashes, untick it.

| Quest controller | What the game gets | In the game |
|---|---|---|
| Left grip or trigger | LB | Left flipper |
| Right grip or trigger | RB | Right flipper |
| Right stick, pulled down and let go | Right stick | Plunger |
| Left stick | Left stick | Nudge, and move in menus |
| A | A | Select, launch |
| X (left hand) | B | Back |
| B | X | |
| Y | Y | |
| Stick clicks | Left / right stick click | |
| Left Menu button, tapped | Start | Pause |
| Left Menu button, held | Back | See below |

The last column is what Zen's pinball games usually do with those buttons; it has not been checked in this game. You can see and change the game's buttons in its controls options. The triggers no longer reach the game as LT / RT, so anything it has on those can't be done from the Quest controllers.

### Pointing at the menus

In the menus you can also point a controller at the game's screen and use it as a mouse: the cursor follows where you point, and the trigger clicks. Keep the trigger held and move to drag. It starts with the right controller; pull the left trigger to point with that one. Press any button or move a stick first, so UEVR knows the controllers are in use.

- It needs **Detect the loaded table** ticked, which is how the app knows you are in the menus. It does nothing on a table, where the triggers stay flippers, and that includes the menu you open while playing.
- While you point off the screen, the trigger works as a flipper button (LB / RB) as before. The grips always do.
- The game's window must be the active one on the PC.
- It does nothing while you hold Menu or the left stick for the camera.

The Meta button on the right controller belongs to the headset and does nothing in the game. Virtual Desktop or SteamVR may also use the Menu button for themselves; if holding it does nothing, use the left stick.

To move the camera, hold the **left stick clicked in** for half a second to start placing (do it again to stop), or hold the left **Menu** button, and:

| Press | What it does |
|---|---|
| Right stick up / down | Raise / lower yourself |
| Right stick left / right | Turn |
| Left / right grip | Move back / forward |
| Left / right trigger | Move left / right |
| A | Recenter on where your head is facing |
| Click the right stick | Undo your height, turn and move |
| B | Change the camera: cuts, locked |

While you do, nothing reaches the game, so the flippers don't move. Click the right stick briefly: holding both sticks in for a second opens UEVR's own menu. These need **Stop the game's camera flying about** ticked.

A gamepad, the number pad and a cabinet board keep working. UEVR ignores the gamepad for about 5 seconds after anything is pressed on the Quest controllers, so use one or the other.

## The camera

The game flies its camera about, which in a headset moves the whole room and the menus with it. With **Stop the game's camera flying about** ticked (the default), the app installs a small script, `vrtm_camera.lua`, in the game's UEVR profile. It should hold the view still and level, and lets you place yourself. None of this has been tried on a headset yet. Other scripts in the profile are left alone, and an edited copy of this one is kept as `vrtm_camera.lua.bak`.

Hold **Back** on a gamepad and press the buttons below. They are named as on an Xbox pad: on a PlayStation pad, Back is **Share**, X is **Square**, Y is **Triangle**, B is **Circle**, LB and RB are **L1** and **R1**, and LT and RT are **L2** and **R2**.

| Button | Number pad | What it does |
|---|---|---|
| D-pad up / down | 8 / 2 | Raise / lower yourself |
| D-pad left / right | 4 / 6 | Turn |
| LB / RB | 3 / 9 | Move back / forward |
| LT / RT | keypad / and * | Move left / right |
| X | 5 | Recenter on where your head is facing |
| B | 0 | Undo your height, turn and move |
| Y | 7 | Change the camera: cuts, locked |

- **Cuts** holds the view while the game's camera moves, then jumps to where it stops. A slow drift is not followed.
- **Locked** holds the view it has.
- **Off** is the game's own camera. Your height, turn and move don't apply.

While Back is held, those buttons should not reach the game.

### Your position is remembered

Each game keeps its own camera setting, height, turn, forward and sideways offset, used for all its tables (unless table detection is on, below). The script writes each change to UEVR's log, and the app reads it when the game exits, or before the next launch if it missed that. **Setup → Pinball FX & M** shows them for each game, where you can edit them or press **RESET POSITION**. Height, forward and side are in game units (about a centimetre), turn in degrees.

### Number pad (experimental)

Off unless you tick **Also place myself with the number pad**. It works without holding anything, with Num Lock on. A cabinet board in keyboard mode sends keys, so a button set to keypad 5 (VPX's **Align VR view**) should recenter here too. Boards in joystick mode aren't Xbox-style controllers, so their buttons should not count as the gamepad ones above.

UEVR 1.05 gives scripts no key presses, so the script asks the game which keys are down. That should work during play, but it may not in menus, the game also sees the keys, and looking inside the game this way may make it less stable. Untick it if the game misbehaves.

### Per-table positions (experimental)

Off unless you tick **Detect the loaded table, and keep a camera position for each**. A second script, `vrtm_table.lua`, then asks the game once a second which table is active and writes it to UEVR's log. What you change with Back held while a table is loaded is saved for that table; the main menu is seen from one fixed place, which nothing you press moves (recentering your head still works there). It also keeps one view for as long as you stay in the menus (taken after about 3 seconds) or on a table (the first place its camera sits still for a second and a half). The first view it takes in the menu room, and the first on each table, is saved; from then on that place is used at once, however the game moves its camera. **Back + X** on a better view replaces it. **Back + X** takes the game's current view again. Detection has found a table in Pinball FX (Deadpool); it only chooses the camera position, and does not change the table or the room around it. **Setup** lists the saved tables, with **FORGET TABLE POSITIONS** to drop them.

The script looks inside the game's objects, which can bring on the startup crash below on a UEVR the fix does not know.

## Missing legs, cabinet and backbox

Tables in these games are built to be seen by their own camera, and in a headset parts are missing. The app can't add them yet. **Diagnostics: list what the game has loaded** installs `vrtm_inventory.lua`, to find out what there is to work with. For now it also installs `vrtm_cabinet.lua`, which is being tried out: a few seconds into a table it puts the intro room's cabinet for that table round it, or builds a frame the same size if that does not load. On a table, Y (Triangle) starts and stops adjusting the score display in the backbox: the right stick moves it, the left stick up and down sizes it. With table detection on, it lists each new screen by itself after 10 seconds there, up to 4 a session. It can also be asked: hold **Back** on a gamepad and press:

| Button | What it does |
|---|---|
| Start | Write the list of loaded meshes and cabinet objects to UEVR's log (lines starting `VRTM inventory:`) |
| Right stick click | Show the next hidden part, and hide the one before |
| Left stick click | Show every hidden part, or hide them all again |

The log is `log.txt` in the game's UEVR profile folder (**OPEN PROFILE FOLDER**); the next launch moves a copy into `vrtm-logs`. Like table detection, it hasn't been run in a game and can bring on the startup crash. Untick it when you're done.

## The DMD and backglass (experimental)

Tick **Show the DMD and backglass in VR** under **Setup → Pinball FX & M**. It is off by default. The game does open the two windows, but nothing has been seen in a headset yet.

The game has a cabinet mode that draws the DMD and backglass in windows of their own. For a VR launch, the app turns that mode on in the game's `Mods\Cabinet\Settings.ini`, and a plugin (`pfx_panels.dll`, in the game's UEVR profile) copies the two windows onto the screen UEVR shows menus on: the backglass at the top, the DMD under it. With table detection on, they show only while a table is loaded. The plugin also keeps the two windows behind the game's window, so they don't take mouse clicks.

The game has no backglass pictures of its own for this mode. It shows ones you put beside `Settings.ini`: `PFX.png` for all tables, or `Table_<id>.png` for one. With no `.png` there, the app turns on the DMD only.

Your own `Settings.ini`, including a real cabinet's setup, is kept as `Settings.ini.vrtm-original` and put back when the game exits. If the app was closed first, it is put back at the next launch from the app, or when you untick the option. Until then, starting the game from Steam shows the cabinet windows.

If something doesn't show, UEVR's log (`log.txt` in the profile folder) lists the windows the game opened, on lines starting `VRTM panels:`. `plugins\pfx_panels.ini` in the same folder sets where each panel sits.

## The startup crash

UEVR 1.05 has a bug that crashed Pinball FX a few seconds after injection, about half the time. Before each VR launch the app puts a small plugin, `pfx_fix.dll`, in the game's UEVR profile, which corrects that one step while the game runs. UEVR's own files are not changed. In testing without a headset, the game crashed in 3 of 6 launches without it and in none of 12 with it. A different version of UEVR is left alone, and its log then says so (`VRTM fix:`).

## The mouse cursor

For a VR launch, `pfx_panels.dll` draws an arrow on the menu screen where the mouse is, and hides it 3 seconds after the mouse stops. It should show in the headset; that has not been tried.

## The crash on closing

With Meta's OpenXR runtime, Pinball FX crashed as it closed, inside Meta's `RuntimeIPCServiceClient_64.dll`, after it had saved. The same plugin should stop that: when the game asks Windows to end it, it is ended at once, before anything unloads. Each time, a line goes into `pfx_quit.log` in the game's UEVR profile folder. This is tested on a small stand-in program, not yet in the game.

The app keeps UEVR's last few logs in `vrtm-logs` in the game's UEVR profile folder (**OPEN PROFILE FOLDER**), to compare a launch that crashed with one that worked.

## Pinball settings for UEVR

Before each VR launch, from the app or the VR lobby, the app writes a handful of pinball-friendly settings into the game's UEVR profile:

- the table stays level instead of tilting with your head;
- menus stay put in the room, 3.5 m away and sized to be readable;
- the Quest controllers are off for the game (on, and UEVR's D-pad shifting off, if you play with them), and UEVR's own menu only opens on a long thumbstick press, closed at start;
- UEVR's startup object search runs as usual (an earlier version skipped it to avoid the crash).

Nothing else in the profile changes, and your original profile is backed up the first time. Under **Setup → Pinball FX & M**, each game has **RESET TO PINBALL DEFAULTS** and **RESTORE MY ORIGINAL**. Untick **Apply pinball settings to UEVR before each VR launch** to leave the profile alone completely, and untick **Show the 'before you start' checklist before launching** to skip the checklist.

## Updates

The app checks for new UEVR releases along with everything else, and **Update all** installs them over your UEVR folder. Game profiles live in `%APPDATA%\UnrealVRMod`, so an update doesn't touch them.
