# Future Pinball

Future Pinball is optional. VPX doesn't need it. It plays in VR through BAM, and it has its own pages under **Setup**.

## Setting it up

1. Go to **Setup → Future Pinball**.
2. Click **INSTALL FUTURE PINBALL + BAM**. The official setup wizard opens. Pick the folder shown on the page. BAM-OpenVR is installed next to desktop BAM when the wizard finishes.
3. If you already have Future Pinball, click **BROWSE** and choose its folder. **INSTALL MISSING BAM-OPENVR** adds the VR loader if it's not there.

Desktop play uses `BAM\FPLoader.exe`. VR play uses `BAM-OpenVR\FPLoader.exe` and needs SteamVR. On a Quest, Quest Link or Virtual Desktop runs under it.

**Run FPLoader as administrator** is optional. Windows shows a UAC prompt on every launch with it on.

The desktop resolution and table view are set in Future Pinball. VR Table Manager doesn't change them.

Cabinet play uses `BAM\FPLoader.exe` too. With the recommended settings on, it leaves your screen settings as they were: the second screen, rotation, arcade mode, full screen, aspect ratio and camera. If VR or desktop play changed them, they're put back before a cabinet launch. This hasn't been tried on a cabinet.

## TerryRed's settings

TerryRed's recommended Future Pinball setup can be applied in one step. Download and extract the Essentials package, then click **APPLY TERRYRED SETTINGS**. The app looks in your Downloads folder first, and asks for the folder if it isn't there.

It installs the desktop BAM settings in `BAM`, the VR settings in `BAM-OpenVR` and the PinEvent V2 defaults in `Future Pinball\Scripts`, and applies the matching Future Pinball settings before each launch. Screen resolution and controls aren't included. **RESTORE ORIGINAL FUTURE PINBALL SETUP** puts things back.

## Centering in VR

Press **F12** in BAM to recenter. If you're still too high afterwards, check the headset software. In Virtual Desktop, turn off **Center Stage Tracking**.

## Controls

**Setup → Future Pinball → Controls** sets the buttons, plunger, nudge and test roller for each controller. Virtual Desktop can show the Quest controllers to Future Pinball as an Xbox gamepad when its gamepad support is on.

Editing a profile only saves it in VR Table Manager. Select each controller profile you use and click **APPLY FUTURE PINBALL SETTINGS** to write it to Future Pinball. Apply again after making changes.

## PuP packs

Future Pinball PuP packs need PinUP Player. The PinUP Popper front end isn't needed. Packs go in PinUP Player's shared `PUPVideos` folder, not in the table's folder. The app looks for an existing install, or you can set the folder on the Setup page. **INSTALL PINUP PLAYER ONLY** installs just the player.

## What doesn't apply

The VPX settings, FIT VR TO ME, VPU Remixes and PINemHi leaderboards are VPX only. Future Pinball tables can still be installed from **Get Tables**, added by hand, put in collections and picked in the VR lobby.
