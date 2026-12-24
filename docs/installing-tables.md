# Installing tables and add-ons

This covers getting a table into VR Table Manager and adding its extras: the ROM, PuP pack, colour DMD, AltSound and backglass. Each part says what to click, then what the app actually does with the files, so if you already know VPX you can see where everything goes.

## Installing a table from the catalog

1. Go to **Get Tables** and find the table. Turn on the VR-ready filter if you only want tables that play in VR.
2. Click the table to see its versions. Each one lists its authors and what it includes (VR room, PuP support and so on).
3. Click **INSTALL** on the version you want.

Where the file is hosted decides what happens next:

- **GitHub and direct links** just download.
- **VPUniverse, VPForums and other community sites** want you to download yourself. The download page opens in your normal browser. Sign in if it asks, accept the site's terms and click Download. The app watches your Downloads folder and takes the file from there. If you saved it somewhere else, click **I SAVED IT…** on the job and point it at the file.

You can follow every install under **Setup → Downloads**. If you close the app halfway through, it offers to finish next time.

### What it does

- **A folder per table.** Each table is put in a separate folder inside your tables folder, named `Name (Manufacturer Year)`, laid out the way VPX 10.9 expects:

  ```
  Medieval Madness (Williams 1997)\
      Medieval Madness.vpx
      Medieval Madness.directb2s     backglass, named to match the table
      pinmame\roms\                  the ROM
      pinmame\nvram\                 high scores and settings
      music\                         table music
      altsound\<rom>\                AltSound
      serum\<rom>\, vni\<rom>\       colour DMD
      pupvideos\<pack>\              PuP pack
      vrtm.json                      what the app installed, for updates
  ```

  This is VPX's per-table layout, so tables play the same if you open them in VPX yourself.
- **Only what belongs to the table is kept.** The download is unpacked, the table and its files go into the folder, and anything else in the archive is left out. Installers and `.bat` files in a download are never run.
- **`vrtm.json`** records which catalog entry and version the table came from, and which add-ons you installed. That's how updates work. You can ignore it, but don't delete it unless you want the app to forget where the table came from.
- **Downloads are tidied up.** By default the downloaded zip is deleted once it's installed. Untick **Delete downloaded files after installing** under **Setup → Downloads** to keep them. Files from an install that failed are always kept.

## Adding a table you already have

- **One table file:** **＋ ADD A TABLE FILE…** on My Tables takes a zip, `.vpx` or `.fpt`. The app guesses which catalog table it is from the file name and asks you to confirm, so it still gets its ROM, add-ons and updates. A table that isn't in the catalog is installed under its file name.
- **A whole existing VPX setup:** **Setup → Visual Pinball X → COPY TABLES FROM ANOTHER VPX INSTALL…** copies its tables, with their ROMs, NVRAM, AltSound, colour DMDs, PuP packs (also from a PinUP Player inside a VPX folder, or the one registered with Windows) and the music their scripts play from a shared Music folder, into the per-table layout above. PuP packs are found in the shared `PUPVideos` folder by the name the script opens, or by the table's ROM when the pack follows the DMD. When all tables are in one folder, a backglass named differently from its table is matched by name ("Attack from Mars (Bally 1995).directb2s" for "AttackFromMars VPW 2.0.vpx") and copied in under the table's name. Copying again from the same install adds what the tables copied earlier are still missing, without replacing anything. Anything expected but not found is listed when the copy ends. The other install isn't touched.
- **Tables somewhere else:** **ADD TABLE FOLDER…** on the same page adds another folder, such as one on a second drive. My Tables and the VR lobby show the tables in all your folders. New installs go into the one marked **INSTALLS HERE**.

### Coming from VPX 10.8

VR Table Manager needs VPX 10.9 or later, with a separate folder for each table.

- **VPX install folder:** a folder with an older VPX in it shouldn't be accepted, because installing 10.9 there would change that install. Choose an empty or new folder, then copy the tables over. A VPX that VR Table Manager installed can be updated where it is.
- **Table folders:** a folder with `.vpx` files loose in it can't be added. The app offers to copy them into table folders instead. The originals are kept, so this needs the disk space for a second copy. The app checks there's room before it starts.
- **Already set up this way:** your tables should still show. **Setup → Visual Pinball X** has a warning and a button to copy them. When everything in the folder has been copied, the folder comes off the list. Nothing in it is deleted.

If the app matched a table to the wrong catalog entry, or didn't match it, use **Fix table match…** in its **⋯** menu. That only changes which catalog table it's linked to, so it gets the right ROM, add-ons, picture and updates. The table's files stay as they are.

If a table keeps asking for an update you already have, pick the same catalog table again in **Fix table match…**. That saves the catalog's current version as the one you have.

## VPU Remixes

A VPU Remix is someone's mod of an existing table: new lighting, physics fixes, a VR room and so on. Most are shared on VPUniverse as a small `.dif` patch, not as a whole table. The patch only works on the exact table file it was made from. So you need that table, at that version, and the remix is made from it on your PC.

### Picking one that fits

A patch made from a different table, or a different version of it, can't be applied. The app warns you about that before you download.

- **In Get Tables**, a remix carries a **VPU REMIX** chip and says which table it needs. If you have that table, it says so. If you don't, it says so, and if yours is a different table it warns that the patch almost certainly won't fit it.
- **Made before your version:** catalog entries are updated in place, so your copy of the base table may be newer than the one the remix was made from. When the remix came out before the version you have, the app tells you it needs an older version. You can still try it.
- **Several `.dif` files on one page:** remix pages often have a patch for each version of the base table. The app names the one to download when it can tell. Check the page's **Original Table Version** field against the version on your table's card.

### Installing a remix

From **Get Tables**, click **INSTALL** on the remix. Or, on the base table's card in My Tables, use **⋯** (MORE) **→ VPU Remixes → Get from the catalog**. That list only shows remixes of this table. The ones that won't fit are marked "needs an older version" or "made for another table" and listed last.

1. If you don't have the base table, the app offers to install it first, then the remix.
2. The VPUniverse page opens in your browser. Download the `.dif` there. The app picks it up from your Downloads folder, the same way it does for tables.
3. The app asks whether to install the remix **as a new table** next to the original, or **in place of** the original.

**Already downloaded a remix?** On the base table's card, use **⋯ → VPU Remixes → Add a remix file you downloaded…**. It takes a `.dif`, a zip with one in it, or a remix someone has already made into a `.vpx`. The app asks which catalog remix it is, or **NOT LISTED** if it isn't in the catalog. It warns you before going on if the catalog says the remix is for a different table, or if the patch's size doesn't match your table.

### What it does

- **The patch is applied to your table file**, and the result is checked to be a readable VPX table. A `.dif` has no checksum, so this is how the app knows it worked. If a download has several `.dif` files, each one is tried until one fits.
- **If it doesn't fit, nothing changes.** You get a message with the size of table the patch expects and the size of yours, and a reminder to check the remix page's **Original Table Version**.
- **As a new table**, the remix is put in a separate folder like any other table. The original stays as it is.
- **In place of the original**, the remix takes over the table's folder and keeps its ROM, NVRAM and add-ons. The original is kept beside it as `<table name>.vpx.original`. **⋯ → VPU Remixes → Put the original back** switches back and removes the remix's table file. Replacing is only offered when the table has a separate folder, so it never touches other tables' files.
- **`vrtm.json`** records the remix, the table it was made from, and the kept original.

## The ROM

Most tables based on a real machine need its ROM to run. The app gets it for you right after the table installs.

- **What it does:** a table loads exactly one ROM, named in its script (`Const cGameName = "mm_109c"`). The app reads that name out of the `.vpx`, so it gets the exact version the table wants, not just one for the right machine. It fetches it from the catalog's ROM link, usually VPForums, in your browser like a table download. The ROM is saved as `pinmame\roms\<rom>.zip` in the table's folder. If the download is a pack of several ROMs, the right one is taken out. Stern's free game code is included.
- **Parent ROMs:** some ROMs are "clones" that only hold the files that differ from another version. They need their parent set beside them, and the app gets that too.
- **ROM ▾ on a table card:**
  - **Get ROM** fetches it again, or for the first time if it was missing.
  - **Get all ROM versions** downloads every version on the ROM page, each under its original name. That's handy if you switch between versions in the script.
  - **Add a ROM zip you have…** copies in one you already have.
  - **Search VPUniverse for the ROM** shows up when the catalog has no download for it, and opens a search.

Tables without a ROM (original tables, most EMs) skip all this.

## Linking tables to the catalog

A table has to be linked to a catalog entry to get updates, add-ons and the right ROM. Tables installed from **Get Tables** are linked already. Tables you copied from another VPX install or added by hand might not be, and show as **UNLINKED**.

- **AUTO-LINK** under **Setup → Updates** links the tables it's sure about, going by the author and version in the file name and Table Info.
- **Fix table match…** in the **⋯** menu links one table by hand.
- The **Linked** and **Not linked** filters on My Tables show which is which.

## The table menu

Besides add-ons and updates, the **⋯** menu on a table card has:

- **Play on desktop**, **Rename…**, **High scores…** and **Collections**
- **Table settings**: edit the table's `.ini`, clear its texture cache, and the VR backglass and PINemHi settings
- **Open**: the table folder, ROM folder or high score (NVRAM) folder, or open the table in VPX
- **Remove table…**

## Add-ons

Each table card has a menu for each kind of add-on the catalog has for that table. Choose one and it downloads and installs like a table. Each menu also has **Add a … you already have**, for an archive or unpacked folder you already have. It's copied in, and the original is left where it is.

Add-ons are recorded in `vrtm.json`, so when a newer version comes out you get an update for it, and updating the table keeps them.

### PuP packs

PinUP Player videos for the backglass, DMD and topper. In VR, VPX shows them on the cabinet.

- **What it does:** VPX's PinUP plugin reads packs from the table's folder, so the pack goes in `pupvideos\<pack>\`. The app finds the actual pack folder anywhere in the download (the one with `screens.pup` and `playlists.pup`) and names it after what the table's script opens, so the script finds it. Only that folder is copied. Option `.bat` files and installers in the pack are never run. When a pack comes with several layouts, the app copies in one that should suit VR, as its `.bat` would. That includes a pack that shows nothing on the backglass until a layout is picked.
- **Future Pinball:** packs are installed to PinUP Player's shared `PUPVideos` folder, selected under **Setup → Future Pinball**. Setup detects common PinUP Player locations and offers the official Player-only install; PinUP Popper is not required. VPX packs remain table-local. The shared folder is used by all Future Pinball tables; removing a pack from one table leaves its files in place while another managed table still tracks that pack.
- **The VR patch** is for tables whose PuP DMD or backglass (PuP pack or `.directb2s`) doesn't show on the VR cabinet. These are tables that were made for older versions of VPX. On a cabinet with one panel for the whole front of the backbox, it can also fill that panel with the PuP pack's backglass. It can also fill a backglass panel or flasher picture, when the video would have a border around it. It's only needed for VR play. The app offers it:
  - **After you copy tables**, in one list of the tables just copied that need it.
  - **After downloads and installs finish**, in one list of the tables installed or updated, including ones that got a PuP pack or backglass.
  - **From VR PATCH ALL TABLES on My Tables** (in VR mode), or **Setup → Visual Pinball X → CHECK ALL TABLES FOR THE VR PATCH**, for every table you have. Tables you said not to patch are listed unticked.
  - **When you play such a table in VR.**

  In the lists, tick the tables to patch. A table where the patch fills the whole front of the backbox starts unticked. Turning off **Offer the VR patch for tables whose backglass or DMD won't show in VR** stops the offers. With it off, **⋯ → Add-ons** also offers **Apply the VR patch** on every VPX table. The original table file is kept, and **Undo the VR patch** puts it back. Nothing is asked when you launch from the VR lobby. Once you've used or declined it, you'll find it under the card's **PUP** and **BACKGLASS** buttons and in **⋯ → Add-ons**.

### Colour DMD

Serum and Pin2DMD colorizations turn the orange dot-matrix display into full colour. ROM tables only.

- **What it does:** they install where VPX's plugins look, named after the ROM the script runs: Serum files as `serum\<rom>\<rom>.cRZ`, Pin2DMD palettes in `vni\<rom>\`. The menu lists this ROM's colorizations first, Serum before Pin2DMD. Encrypted `.pac` files can't be read by VPX's plugin, so downloads that only have those are refused. Colorizations in older layouts (`altcolor\`, `pinmame\altcolor\`) are moved to the right place.

### AltSound

Remastered or re-orchestrated soundtracks that replace the ROM's original sound. ROM tables only.

- **What it does:** the pack goes in `altsound\<rom>\`. It works with `altsound.csv`, `g-sound.csv` and the older PinSound folders. Packs in the older `pinmame\altsound\` layout are moved there.

### Backglass

A `.directb2s` backglass, shown beside the table on the desktop, or in VR when VPX adds a backglass to the room.

- **What it does:** the file is copied beside the table as `<table name>.directb2s`, whatever the download calls it, because that's the name VPX's B2S plugin looks for. If an archive has several, the one already named like the table wins, otherwise the biggest, and the job tells you which one was used. If a table update changes the table's file name, the backglass is renamed to match.
- **No backglass in VR:** VR Table Manager leaves VPX's added backglass off for tables tagged VR or Hybrid, since most of them come with a backbox. If a table doesn't have one, the headset shows no backglass, and on many older tables no scores either. Set **My Tables → the table's menu → Table settings → VR backglass** to **On**. **Off** removes a panel that's in your way.

### Rules

**RULES ▾** opens The Pinball Primer's rules and strategy page for the real machine, and the catalog's instruction cards, in your browser. Nothing is installed.

## Fixes made for VR

Some tables need changes to work in the headset with VPX 10.9. The app does these when you play in VR:

- A VR room that's switched off, either in the table's script or in its table options, is switched on. It's switched back off for desktop play (**Turn on a table's VR room for VR play** under **Setup → Visual Pinball X → While playing VPX**).
- A PuP pack's speaker panel frame, or a FullDMD backdrop left on the backglass, is turned off. The original `screens.pup` is kept.
- A PuP pack in the wrong folder is moved to the folder name the table's script opens.
- A table with a PuP pack and a **VR PUP** option in VPX's table options, set to off by default, has it turned on. If you've set the option yourself, it's left as it is.
- VPX's ScoreView plugin is left off in VR, since VPX closes while loading it.

The backglass or PuP DMD screen on some older VR tables no longer works, because VPX changed how flashers and backglass screens show a picture. The app offers to patch that one for VR play instead of doing it automatically, see [PuP packs](#pup-packs).

## Turning the plugins on

The add-ons above need VPX's plugins switched on: PinMAME, Serum, VNI, AltSound, AlphaDMD, PinUP, FlexDMD and B2S. AlphaDMD draws the scores on the cabinet for some older tables, such as Halloween 1978-1981. The app turns them on for VR and desktop play by default. Each group has a switch under **Setup → Visual Pinball X → While playing VPX**. They're set in the app's VR and desktop settings files, not in your `VPinballX.ini`. See [VPX settings for VR and desktop play](vpx-settings.md).

## Updates

The app checks for new versions every time it starts, or when you click **CHECK NOW** under **Setup → Updates**.

- **Tables:** when the catalog has a newer version of a table you installed, it shows an update. It goes by the version saved at install, or the one in the table's file name when that's newer. **SHOW THEM** on My Tables, or the **Updates** filter, lists them. Updating installs the new version into the same folder and removes the old `.vpx`, but keeps the ROM, NVRAM (your high scores), PuP pack, colour DMD, AltSound, backglass and the table's settings. Its favourite star and play history carry over too.
- **Add-ons:** a newer PuP pack, colorization, AltSound or backglass shows up the same way. **UPDATE ADD-ONS** replaces the installed one.
- **Visual Pinball X and UEVR** are updated from their GitHub releases. Only VPX 10.9 and later is offered. To pick a particular build, use **CHOOSE A BUILD…** under **Setup → Visual Pinball X**, which also has a switch for nightly builds.
- **BAM** updates are checked for Future Pinball.
- **VR Table Manager** asks to update when a new release is out. It closes, updates and opens again, and your tables and settings stay as they are.

**Update all** does VPX and UEVR first, then every table with an update, one at a time.

## Download settings

**Setup → Downloads** also sets how many downloads run at once, hides adult-themed tables, and picks the order **Get Tables** opens in (**Recently updated** by default).

## Removing a table

**Remove table…** in the **⋯** menu deletes the table's whole folder, ROM, add-ons and high scores included. It asks first, and it won't while a download or update for that table is still running.
