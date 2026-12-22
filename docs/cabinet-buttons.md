# Cabinet buttons and game controllers in the VR lobby

You don't need the VR controllers to pick a table in the VR lobby. A pinball cabinet controller (PinOne, PinOne mini, Pinscape, Zeb's, DragonFly and the like) or an ordinary game controller (Xbox, PlayStation, Switch Pro) works too.

## Cabinet controllers

There's nothing to set up. The lobby uses the buttons you set up in VPX, so if a button works in a table, it works in the lobby.

On a cabinet, the lobby and cabinet play use the cabinet's keys. **Setup → VPX controls** has a **Cabinet** column for them, and **Save keys for → Cabinet play only** sets a key for the cabinet alone.

| Cabinet button | VPX's default key | In the lobby |
|---|---|---|
| Left / right flipper | Left / Right Shift | Previous / next table. Hold to keep going; it speeds up. |
| Left / right magna-save | Left / Right Ctrl | Previous / next letter (or manufacturer, decade) |
| Start | 1 | Play the selected table |
| Launch ball | Enter | Play |
| Lockbar fire | Left Alt | Play |
| Coin | 5 | Next filter (All, VPX, Favourites…) |
| Extra ball / Buy-in | B | Random table |
| Align VR view (recenter) | Keypad 5 | Recenter: you stand where the lobby expects you, facing the selected cabinet. Turn to face the way you want first. |
| Exit Game | Esc | **Hold 1 second** to leave the lobby. A short press opens or closes the [table list](vr-lobby.md#the-table-list), so leaving a table with Exit can't close the lobby too. |

Favourites still need the VR controller's right grip (or a game controller's X / Square).

Playing VR at your cabinet? Set up **Fit VR to me** so every table's lockbar lands on your real one: see [Playing at a cabinet or controller stand](vpx-settings.md#playing-at-a-cabinet-or-controller-stand).

The lobby reads the buttons from the settings VR play uses, or the cabinet's when it's on the cabinet. Those are the control mappings in VPX's in-game input settings, where a joystick shows up as **SDLJoy** followed by a long code (Pinscape boards, PinOne in joystick mode and other USB controllers all look like this). Joystick buttons and d-pad directions count; analog axes like a plunger or nudge don't. A button you never changed uses VPX's default key from the table above.

### Keyboard mode and joystick mode

Cabinet boards send their buttons either as **keyboard keys** or as **joystick buttons**. Many, PinOne included, can do either. Both work in the lobby, with one difference:

- **Keyboard mode:** key presses only reach the window that has focus. The lobby brings itself to the front when it starts and when you come back from a table, but Windows doesn't always allow that. If the buttons do nothing, click the **VR Pinball Lobby** window on the desktop once.
- **Joystick mode:** works whether or not the lobby window has focus.

## Game controllers (Xbox, PlayStation…)

Plug one in (USB or Bluetooth) and it works in the lobby, whatever VPX has set:

| Xbox | PlayStation | In the lobby |
|---|---|---|
| Left stick, d-pad ← → | Left stick, d-pad ← → | Previous / next table |
| Left stick, d-pad ↑ ↓ | Left stick, d-pad ↑ ↓ | Previous / next letter |
| LB / RB | L1 / R1 | Previous / next table |
| A, Start (Menu) | Cross, Options | Play |
| B | Circle | Next filter |
| X | Square | Favourite / unfavourite |
| Y | Triangle | Random table |
| Back (View) | Share | Press for the table list; hold 1 second to leave the lobby |

With the [table list](vr-lobby.md#the-table-list) up, the d-pad and left stick up and down move a row at a time, and the left stick left and right jumps a letter.

In a table, the controller does what you set up in VPX.

## Moving around the manager

The same buttons move around the manager itself, in every play mode, from a keyboard (a cabinet board that types keys) or a joystick or game controller. It uses what you've set up in VPX, so there is nothing else to set. Turn it off under **Setup → VPX controls → Moving around the manager**.

| Button | In the window | In a drop-down or menu |
|---|---|---|
| Left flipper | Move left | Up |
| Right flipper | Move right | Down |
| Left magna-save | Move up | Up |
| Right magna-save | Move down | Down |
| Start, Launch or Lockbar | Press the button you're on | Choose the item |
| Exit game | Back to My Tables | Close it |
| Credit 1 | Next tab (My Tables, Get Tables, Setup) | |
| Extra ball | Next play mode (VR, desktop, cabinet) | |

The first press picks a place to start. A control with an orange border is the one you're on. Holding a left, right, up or down button repeats it.

- It uses the buttons for the play mode picked on My Tables, so pick Cabinet to use the cabinet's.
- It only listens while the manager is the window in front, and it stops while a table you started from the manager plays. A controller also works in the app's own pop-ups: the first press lights a button, the directions move, A or Start presses it and B closes. A keyboard uses Tab, Enter and Esc there, and Windows' file pickers need a mouse or keyboard. Credit and Extra ball do nothing while a menu is open.
- A Shift, Ctrl or Alt button acts when you let go, and only if you pressed nothing else meanwhile, so Shift+Tab and Ctrl+1 still work. Typing on the keyboard in a box doesn't move anything. A controller can move out of a box, and left and right change a number box or slider.
- A game controller is read two ways: the buttons VPX has set first, then its standard layout for the rest. In the manager the standard layout is the d-pad to move, A or Start to press, B or Back to go back, the left and right bumpers (L1 and R1) to change tab, and Y to change the play mode.

## Couch mode

Couch mode shows your installed tables full screen, to pick and play from the couch. Press **COUCH MODE** on My Tables or F11. **Start in couch mode** opens the app straight into it. The picked table also has **Play** and favourite buttons on screen, for a mouse or a pointer. To move along the list with those, use the arrows at the sides, the mouse wheel, or drag the cards.

It has one list at a time: Recently played, Favourites, Most played, All tables, then your own collections and saved smart ones. A table plays in the mode picked at the top (VR, Desktop or Cabinet).

| Button | Keyboard | In couch mode |
| --- | --- | --- |
| Flippers, D-pad left and right | ← → | Move along the list |
| Magna-save, D-pad up and down | ↑ ↓ | Change list |
| Start or Launch, A | Enter, Space | Play the table |
| Bumpers | Page Up, Page Down | Jump to the next or previous letter (five tables on, in a list that isn't A–Z) |
| X (Square on PlayStation) | F | Favourite on or off |
| Y (Triangle on PlayStation) | | Change the play mode |
| B (Circle on PlayStation) or Back, Exit | Esc | Leave couch mode |

### Sideways screens

**Setup → Pinball cabinet → Table manager and couch mode** turns the table manager and couch mode 90° clockwise or counterclockwise, for a screen that stands sideways while Windows shows it as landscape. Each has a setting of its own, so you can turn one and not the other. It works for cabinet and desktop play. The pop-ups, dropdowns and menus turn too, and couch mode uses a tall layout. A screen that Windows already shows as portrait needs no turn.

The mouse pointer still moves as Windows sees the screen. This setting doesn't change the lobby or tables.

## If a button does nothing

1. **Close the lobby and open it again.** A controller plugged in while the lobby is open is picked up too, but this rules out anything left over.
2. **Look at the lobby's log.** It's the newest `godot*.log` in `%APPDATA%\Godot\app_userdata\VR Pinball Lobby\logs`. Near the top you'll find:
   - `Cabinet buttons: PrevTable: key 225, button 0; …; joysticks: 03008a6d…`: the buttons read from VPX. Keys are SDL key numbers (225 is Left Shift, 229 Right Shift, 30 the 1 key, 40 Enter, 41 Esc); `button 3` is a joystick button. `joysticks:` lists the boards VPX has buttons for, by their ID (the code after `SDLJoy_` in VPX's settings). If there are no `button` entries, VPX has no joystick buttons mapped.
   - `Joystick 0: mjrnet Pinscape Controller, GUID 03008a6d… (uses the VPX joystick mapping)`: every controller the lobby can see, with its ID. **Uses the VPX joystick mapping** means a cabinet board in joystick mode. **Game controller** means the layout above.
   - Each button you press: `Joystick 0 button 3`.
3. **What it means:**
   - **No `Joystick` lines when you press buttons:** the lobby isn't getting them. In keyboard mode, see the focus note above. Otherwise check the board works in VPX, and in Windows' **Set up USB game controllers**.
   - **Joystick presses show but nothing happens:** the button isn't mapped to a flipper, Start or similar in VPX, or it's mapped on another board. Compare the board's GUID with the ones after `joysticks:`. Map the button in VPX, then reopen the lobby.
   - **A button does the wrong thing:** compare the logged button number with the one VPX shows for it, and [open an issue](https://github.com/mikebm/VRTableManager/issues) with both numbers and the board's name from the log.
   - **Your cabinet board shows as a game controller:** it gets the game controller layout above instead of your VPX buttons. [Open an issue](https://github.com/mikebm/VRTableManager/issues) with the board's name and GUID from the log.

Joystick buttons only count on the board VPX has them mapped for, so a game pad or a second board left plugged in doesn't move the lobby. If none of the connected joysticks is one VPX names, the mapped button numbers work from any joystick that isn't a game controller.

## Cabinet feedback (DOF)

With **Setup → VR lobby → Cabinet feedback (DOF)** on, the lobby fires your cabinet's DOF effects as you browse: flipper pulses, lights, shaker and so on. It's off by default.

You don't have to install DOF separately. VPX comes with a DOF plugin (libdof, in VPX's `plugins\dof` folder), and the lobby can use it. It picks the DOF your tables use:

- **VPX's DOF plugin** when it's switched on in VPX's settings. Its config goes in a `directoutputconfig` folder inside the **DOF Path** set for the plugin, or VPX's preferences folder (`%APPDATA%\VPinballX\10.9`) when that's empty.
- Otherwise, **DirectOutput** if you've installed it (the classic .NET DOF, usually in `C:\DirectOutput`, config in its `Config` folder).
- Otherwise, VPX's DOF plugin anyway.

Setup shows which one it found, and for VPX's plugin the folder it reads the config from, with a warning when there's no config in it yet. Either way, DOF does nothing until it has your config from the DOF Config Tool. The classic DirectOutput may still be worth having for Philips Hue lights and SSF (sound-based feedback): [libdof's README](https://github.com/vpinball/libdof) lists them as not supported yet.

The lobby uses your usual DOF config (`GlobalConfig_B2SServer.xml`, the one your tables use). **Effects** under Cabinet feedback picks which effects it fires:

- **Basic** uses the DOF test table (**dof_test**) that comes in DOF Config Tool downloads, so it should work without setting anything up: the flippers fire your flipper solenoids, and so on (see the table below).
- **PinUP Popper's menu** fires the effects set up for Popper's menu: the **pinupmenu** table in the [DOF Config Tool](https://configtool.vpuniverse.com). If you've set them up for Popper, they should work in the lobby as they are. To add or change them, edit the pinupmenu table in the Config Tool, then download and install your config again. Most configs have a pinupmenu table with nothing set up for these events, and then nothing fires.
- **Automatic** (the default) uses Popper's menu when your config's pinupmenu table uses any of the events below, and basic otherwise. Setup says which one it picked.

| In the lobby | Popper's menu | Basic (dof_test) |
|---|---|---|
| Left / right flipper (previous / next table) | E800 GamePrior / E801 GameNext | E101 / E102: left / right flipper |
| Left / right magna-save (previous / next letter) | E805 PagePrior / E804 PageNext | E103 / E104: left / right slingshot |
| Start (play) | E806 GameStart | E112 / E119: shaker and strobe |
| Coin (next filter) | E802 ListNext | E105: a bumper |
| Favourite on / off | E816 FavAdd / E817 FavDel | E106 / E107: bumpers |

Each event is pulsed for 150 ms; durations and blinks set in the Config Tool take it from there.

When a table starts, the lobby lets go of DOF so the table's DOF can use the output boards. Letting go turns every output off, so the Start effect (E806) only gets under a second, and a longer one set for it in the Config Tool gets cut short. DOF comes back on when you return to the lobby.

If nothing fires, look in the lobby's log (see above) for lines starting `DOF:`. `effects from table …` says which effects it fires and why. `ready …, global config …` means it's running with that config. With VPX's plugin, `global config none` is fine as long as the same line counts one or more table config files; with none of either it has nothing to fire. `error …` says why it isn't running, and `not found` means the lobby found neither VPX's DOF plugin nor `DirectOutput.dll`.
