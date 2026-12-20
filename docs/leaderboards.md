# Online leaderboards (PINemHi)

[PINemHi](https://www.pinemhi.com/) is a free community high-score service for Visual Pinball. With it turned on, VR Table Manager sends your new scores there when you quit a table, shows the leaderboards in the VR lobby and on My Tables, and can put a floating leaderboard beside the table in VR.

It's off until you turn it on. PINemHi is a separate program, not part of VR Table Manager, and you choose whether to install it.

## Set it up

1. In **Setup → Leaderboards**, click **INSTALL PINEMHI**. It downloads the current version from [pinemhi.com](https://www.pinemhi.com/) into `%LOCALAPPDATA%\VrTableManager\PINemHi`. If you already have PINemHi, click **BROWSE** and choose its folder instead (it needs to be one you can write to, not under Program Files).
2. Click **CREATE AN ACCOUNT** and choose a name on [the site's sign-up page](https://www.pinemhi.com/join_form1.php). If you already have an account, skip this.
3. Enter your name and code and click **SAVE**. They're saved in PINemHi's `pinemhi.ini`, not in VR Table Manager.
4. Tick **Use PINemHi**.
5. Turn tables on: tick **For every table it supports**, or use a table's **⋯ → Table settings → PINemHi**. A table can be **On**, **Off**, or **Same as all tables**. A `.vpx` lying loose in the tables folder has no separate setting and follows the one for all tables.

Windows Defender sometimes flags PINemHi's monitor program. That is common for programs made with AutoHotkey.

A table that's on shows a **PINEMHI** badge. It works with Visual Pinball tables that run a ROM PINemHi knows, and with [tables without a ROM](#tables-without-a-rom) that carry PINemHi's code. Other tables get no badge; the table's PINemHi menu item says why in its tooltip. Future Pinball and Pinball FX tables aren't covered.

## Tables without a ROM

Originals and remakes without a ROM (Total Nuclear Annihilation, The Matrix, Batman 66 and others) report their scores through code in the table's script. Some tables come with it. For the others, the app fetches the code from [pinemhi.com's script page](https://www.pinemhi.com/code.php), for that one game, when you switch PINemHi on for the table or launch it.

The code is put into a copy of the table's script that sits beside the table (`<table>.vbs`), between marker lines, and the app's copy is taken out again when PINemHi is switched off. The table's `.vpx` is not changed. The copy is made for desktop and VR launches alike. If the table's script doesn't have the line the code goes after, nothing is added and the launch says so.

For a table whose script calls `romsub`, the app copies `romsub.exe` from the PINemHi folder into the table's folder, points PINemHi at the folder the table writes its score to, and runs the monitor while you play. These tables don't get the panel in the headset.

## What happens when you play

The same happens from My Tables, the VR lobby and [`--play`](command-line.md), in VR or on the desktop:

- The app points PINemHi at the table's scores and starts its monitor before VPX.
- When you quit, the monitor sends your score to pinemhi.com if it changed, and downloads the leaderboards.
- The app then stops the monitor and puts your PINemHi settings back.

If any of this fails, the table still starts. `%APPDATA%\VrTableManager\play.log` says what happened.

Only scores made while PINemHi is on for the table are sent. Older entries on your machine aren't uploaded.

### Keys and PINemHi's settings

PINemHi's monitor takes its hotkeys away from every program while it runs. While a table plays, the app moves them to F13–F18, which keyboards don't have, and turns off its popup and auto-rotate. Its **F3** key is built in and can't be moved, so F3 shouldn't reach VPX during play.

The app also changes `VP=` (the nvram folder) to the table's own, because PINemHi reads only one folder; for a table without a ROM it changes `USER=` instead. All of these are put back after the game, or the next time VR Table Manager starts if a game ended in a crash. The first time, your `pinemhi.ini` is copied to `pinemhi.ini.vrtm-backup`.

If a PINemHi monitor from another folder is already running, or one the app can't look at (started as administrator), the app leaves it alone and sends nothing for that game. If the monitor in your PINemHi folder is set to run as administrator (its Compatibility tab), the app can't start it either. In both cases Setup → Leaderboards says so, and tells you what to change. If you keep the monitor running yourself from the folder you chose (at sign-in, or from a front end), it's stopped for the game and started again afterwards with your settings.

### Changing PINemHi's settings

**Setup → Leaderboards → PINemHi settings** edits `pinemhi.ini` for you: which lists the popup shows (your scores, special scores, best scores, friends' scores, cup standings, badges), whether dates and times are left off, how many scores each list shows, up to nine friends' pinemhi.com names, and the hotkeys. Click **SAVE** to write them. While a game is running the hotkeys are left alone, since the file holds the moved-aside keys then.

These settings apply to PINemHi's popup. During a game played from this app the popup is off and its keys are moved aside, as described above.

## Seeing the leaderboards

- **VR lobby:** the scores over the picked cabinet take turns: your scores on this PC, then PINemHi's boards. Click the **left stick** (Ctrl+L on a keyboard) for the next one.
- **My Tables:** **SCORES** on a table, or **⋯ → High scores…**. This is there for every VPX table, with or without PINemHi.

PINemHi's boards are as it last downloaded them, which is when you last played the table. A table you haven't played with PINemHi on shows the scores on this PC, and the cup standings if PINemHi has downloaded those.

## The panel in the headset

**Setup → Leaderboards → Panel in the headset** puts a leaderboard beside the table, on the left or the right. It's off until you choose a side. It shows in VR only, and needs VPX's built-in PinMAME (the default).

Unlike the rest, this **changes the table file**. On the next VR launch the app:

- adds a display for the panel to the `.vpx`,
- points the table's own DMD displays at the game's DMD, so the panel doesn't take them over,
- keeps a full copy of the table as it was beside it (`<table>.vpx.pinemhi.bak`), which takes as much disk space as the table,
- adds the panel's code to the script VPX runs for VR play (a `.vbs` beside the table).

Turning the panel off, or the table's PINemHi off, takes it out again. With the panel setting changed for every table at once, each table is put back the next time you launch it.

Some tables don't get the panel, though their scores are still sent: ones that draw the DMD themselves (FlexDMD, UltraDMD or a PuP pack), ones with no DMD display (alphanumeric machines), and ones that already come with a PINemHi panel.

## Turning it off

Untick **Use PINemHi**. Nothing is sent, the lobby shows only your local scores, and a table with a panel has it removed the next time you launch it. To remove PINemHi itself, delete its folder (your account name and code are in its `pinemhi.ini`).

## World top 10

The scores window has a **World top 10** tab, read from pinemhi.com's public score search. It needs no account and no
PINemHi install; an account is only needed to upload your scores.

- It asks only when you open a table's scores, and only about that table. The site gets the game's name.
- Responses are kept for 6 hours (the list of games for 7 days) in `%APPDATA%\VrTableManager\world-scores`.
- The table is matched by its name, maker and year, and by its ROM when it has one. A shortened name ("TRON Legacy"
  for "Disney TRON Legacy") counts only when the ROM agrees. A table that doesn't match says so.
- The tab names the game it's showing. A retheme that plays another machine's ROM shows that machine's scores,
  because that's where its scores go.
- There's no official API, so a change to the site can stop this working.
