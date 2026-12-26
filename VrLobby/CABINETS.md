# VR lobby: playfield depth, cabinet art and 3D toys

How the VR lobby turns a `.vpx` into what you see: a playfield with depth, and a cabinet with the table's art on it. VPX has no field that says "this picture is the side art" or "this part is the back board", so all of this is worked out from names, shapes and where things stand. The code is in `VrTableManager.Core/Services/Vpx/VpxCabinet.cs` and `VpxImages.cs` (reading the table) and `VrLobby/scripts/` (showing it).

Units: VPX measures in VPX units (50 units = 1 1/16 inch, about 0.54 mm each). VPX space has x to the right, y towards the player and z up, with the playfield's back edge at `Top` and its front at `Bottom`. The lobby's space has x right, y up and z towards the player.

## 1. Reading the table

`VpxCabinet.Read` opens the compound file and reads the BIFF records of every primitive, VPX wall and VPX ramp: name, visibility, transform, picture, material, part group, and the decoded mesh (zlib-compressed vertex and index arrays). Walls become meshes of their sides. Collections (named groups the script switches together) and materials are read too, along with the playfield rectangle (`LEFT`/`TOP`/`RGHT`/`BOTM`) and its slope range (`SLOP`/`SLPX`).

Parts in a part group placed in cabinet or room space (`SpaceOf(group) != 0`) are never treated as playfield parts.

**Parts hidden in VR.** A part the script hides inside an `If RenderingMode = 2` block or line, and never shows in one, is left out of the cabinet and the toys (Creature from the Black Lagoon's desktop rails and lockdown bar, which showed through its VR ones). A nested `If` or `Select`, the `Else` branch and a condition with `And` don't count.

**Script-shown parts.** Many tables save parts hidden and show them from the script. A part that the script sets `.visible = 1` and never sets `.visible = 0` is treated as shown, but only if it stands round the playfield (inside its outline and up to 40 cm above it). Elvira's printed inner walls (`Cab_Black`) are found this way. Anything the script also hides somewhere is shown only in one mode or by an option, so it keeps the file's visibility.

## 2. Playfield height map (depth for the playfield video)

The lobby plays a flat top-down video of each playfield. To make ramps and toys stand up, it uses a height map of the playfield and a parallax shader.

### Building it: `VpxCabinet.HeightMap`

1. **What goes in**:
   - Every visible 3D primitive in playfield space. Cabinet, room, glass, reflection and shadow parts are left out by name (`HeightMapSkip`: pincab, cabinet, blade, side rails, lockdown bar, backbox, backglass, room, floor, glass, shadow…), as are VPW lightmap overlays (`LM_…`) and post bolts.
   - VPX's own ramps (`RampTriangles`): their floors and walls, built the way VPX builds them.
   - VPX walls are **not** included, so older tables built from walls come out mostly flat.
2. **Projection**: each vertex goes through the part's full VPX transform (scale, rotate, translate, position). x and y are then mapped onto a 384 × 768 grid covering the playfield rectangle, with row 0 at the back like the video. z is kept as height above the playfield.
3. **Pass 1, the tops** (`Raster` with no underside buffer): every triangle is scan-converted with barycentric weights at pixel centres, and each pixel keeps the **highest** z that covers it.
   - Triangles seen edge-on (a wall seen from above) mark the pixels they pass over with their top edge, but only when they are at most a couple of pixels wide in one direction.
   - Triangles entirely above 1.5 × the top limit (a backbox or topper) are skipped.
4. **Pass 2, the undersides**: the same triangles are drawn again. For each pixel this keeps the **lowest** z that still belongs to the top layer, meaning within `HeightMapLayer` (30 units, about 1.6 cm) of that pixel's top.
   - A ramp floor or plastic is a few millimetres thick, so the playfield shows under it.
   - A solid toy becomes a shell, dark underneath.
5. **Normalising**: both maps are divided by `HeightMapTop` (400 units, about 22 cm, roughly glass height) and clamped to 0–1. The underside is never allowed above the top.

### Storing it: `PlayfieldDepth.Load`

- The map is saved as an RGB PNG (red = tops, green = undersides) as `heights-v3.png` next to the table's lobby video frames. Re-recording the video therefore drops it too.
- If less than 3% of the playfield has anything on it (`Coverage < 0.03`), there's nothing worth showing. A `heights-v3.none` marker holding the table file's size and date stops it being read again until the table changes.
- The file is written to a temporary name and renamed into place, because the background warm-up and the selected table can build the same map at once.

### Showing it: the `PlayfieldDepth` shader

- The playfield quad is lifted to glass level. `DepthOf` sets the depth from glass level down to the playfield: the height that 99.95% of pixels stay under, so one tall back decoration doesn't sink the whole table.
- For each pixel, each eye's view ray is stepped 64 times from glass level down through the map, then refined with a 6-step binary search. It stops at the first point that is inside something: below a pixel's top and above its underside. If it hits nothing, it stops at the playfield.
- **Shading**, because the video only ever saw things from above:
  - tops are drawn slightly brightened;
  - sides (a ray that entered below the tallest neighbour, or a steep slope) are drawn dark;
  - playfield seen under a ramp or plastic is drawn in shadow.
- Four rays per pixel are averaged to smooth edges. Both eyes are traced separately (`EYE_OFFSET`), which gives real stereo depth and parallax as your head moves.

## 3. The VR cabinet that comes with a table: `VpxCabinet.Load`

### Picking cabinet parts: `Pick`

1. **Candidates by name** (`LooksLikeCabinetPart`): pincab, cabinet, cab, backbox, backglass, lockdown, side rail, legs, coin door, grilles, speakers, DMD, buttons, blades, apron, plunger and so on, or "Cab" as a camel-case word (`TAFCabLeft`). Excluded:
   - room parts (floor, wall, poster, lamp…);
   - unlit copies (`…_off`, `…gioff`);
   - VLM lightmaps;
   - the playfield glass.
2. **VR cabinet collection**: if the table lists its cabinet in a collection named like `VRCab`, `VR_Cabinet`, `VRCabinet` or `VR_Table`, a hidden part outside it is taken as a desktop or cabinet-mode part and left out (blades always count). This only applies if the cabinet body survives the filter. A cabinet left with no side rails or lockdown bar gets its hidden ones back: they're shown by an option in the script (Teenage Mutant Ninja Turtles's "Cabinet Mode", Ghostbusters LE's "Cab Rails"). Rail screws and bolts don't count as rails.
3. **The body anchors everything**: the biggest part named like a cabinet body (`cabinet`, `cab`, `cabmain`, `cab_body`). Candidates must lie within 60 cm of it.
   - Parts lying on the playfield itself must have a strong cabinet name (pincab, apron, blade, side rail, lockdown).
4. **Parts by place** (`ByPlace`): anything shown within 10 cm of the body's outline that isn't on the playfield, whatever its name. Very detailed parts (over 10,000 vertices) are skipped, and only one of each set of script-swapped copies is kept.
5. **The table's walls** (`PlayfieldWalls`), found by shape. A simple, opaque, visible part (at most 2,000 vertices) counts if it is one of:
   - a side wall: runs along at least 80% of the playfield, reaches both sides, and stands up to about rail height;
   - a back board: stands across the back, within 10% of the length from the back edge (`BackZone`), reaches both sides, and is at rail height;
   - a low wooden board: an inch-high strip along one edge.

   Seen from above, a side wall must keep to the edges, so a guide wall running through the middle is rejected. A back board skips that test, since a flat upright picture such as Dungeons & Dragons's `Backdrop` covers nothing seen from above.
6. **Baked back board** (`BakedBackBoard`): VPW tables bake the board into a `BM_` mesh. If no back board was found, its upright triangles across the back become a separate part.
7. **Back-board mounts** (`BackBoardMounts`): textured parts no more than 2 cm deep that hang on the face of a back board, within its width and height and from its front face to 2 cm in front of it. Board art often has black windows where these hang (Elvira's Monster Slide and Dead Heads).
8. **Cleanup**: unlit copies are dropped when a lit one was picked, and near-identical copies in the same place are dropped.

### After picking

- **Pictures the script sets** (`ScriptImages`): a part with no picture in the file takes the first plain `Part.image = "name"` in the script, unless the script can hide that part.
- **Back boards in the same place** (`DropHiddenBackBoards`):
  - An untextured board that a textured one covers is dropped.
  - A board shut wholly inside another is dropped.
  - A VR cabinet collection's board within 1 cm of the table's art board is dropped, and the art stays (Elvira's dark `Pincab_Backwall` over its bats).
  - A board that only reaches past the art stays.
- **Edge parts** (`EdgePrims`): the table's other visible, textured parts that stand along the playfield's sides (outer eighth, at least 40% of its length) or across its back (back eighth, at least half its width), 2–40 cm tall, and that weren't considered as cabinet parts. Parts the cabinet pass dropped don't come back here. Edge parts are kept apart from the cabinet: they don't count towards its size or levelling, and the lobby uses them only as a source of wall art (below).
- **Placing it**:
  - Meshes are moved into lobby space.
  - Back boards whose art starts up to 3 cm above the playfield are stretched down to meet it.
  - The cabinet is tipped forward until its front and back legs stand on the same floor.
  - The playfield is sloped at the table's `SLOP`/`SLPX` (falling back to the legs' slope).
  - The result is moved so the feet are at y = 0, it's centred across, and its front is at the lobby's front line.
- **Cache**: `VrLobby/scripts/CabinetCache.cs`, under `%APPDATA%\VrTableManager\vr-lobby\cabinets`. Its `Version` goes up whenever any of these rules changes, so every table is read again.

**Walls only.** A "cabinet" whose playfield isn't at least 40 cm off the floor (`RealCabinet.Stands`) isn't shown as one: JP's Ghostbusters Slimer has only side and back walls. The table gets the default cabinet, with those walls on it.

## 4. Dressing the default cabinet with a table's art

A table that doesn't come with a VR cabinet, or with **Generic cabinet** chosen, is shown on the default cabinet: Medieval Madness's VR cabinet, shipped as `VrLobby/cabinet/default.cab` with its pictures blanked. `Cabinet.ShowReal(template, borrowed: true, artFrom: the table's cabinet)` puts the table's art on it.

### Backbox and backglass

Backglass picture, first found wins (`Main.BackglassFor`, `LobbyArt.BackglassFor`):

1. your own picture;
2. the installed `.directb2s`;
3. the table file's own backglass (`VpxImages.PickBackglass`): named like a backglass or translite, 0.9–1.9 wide per tall, at least 600 px, biggest wins. It's rejected if it's see-through (`ArtLoader.ClearShare` over 5%) or cut out in the middle (`HoleInMiddle`);
4. the catalog picture: a backglass listing not marked FullDMD when there is one, as those are mostly photos of a backbox front.

How it's shown:

- **Whole front**: a catalog picture under 1.5 wide per tall, or anything else under 1.18, is taken as a photo of the whole backbox front (glass plus speaker panel).
  - The template's grilles and DMD are hidden, so speakers aren't doubled.
  - The picture is stretched over the backbox's front opening.
  - A wide picture makes the backbox shorter, to between 75% and 100% of its height.
- **Glass only**: the picture goes in the backglass, and a `.directb2s` grille is cropped off.

### Body and blades: the community kit sheets

Many VR tables use the community PinCab kit, whose sheets are mapped the same way on every table: `PinCab_Cabinet` (square), `PinCab_Backbox` (1:2) and `PinCab_Blades`.

- A table's kit sheet is put on the template only if `RealCabinet.SameSheetLayout` agrees that the table's parts use the sheet like the template's do: for each face direction, the texture rectangles overlap by more than half. A sheet that only borrows the kit's names but is laid out differently (Fish Tales) would come out scrambled, so it's skipped.

### Inner walls above the playfield and the back panel

**The table's walls, transplanted** (`RealCabinet.OwnWallsOn`), which both lists below use:

- Take every textured face from the table's cabinet and edge parts that stands upright (|normal.y| ≤ 0.5), lies inside the playfield's outline, and is from 6 cm below to 30 cm above the playfield.
- Sides: faces facing inwards, in the outer quarter of the width.
- Back: faces facing forwards, in the back 7.5% of the length.
- Each face keeps its material and texture coordinates. It is mapped from the table's playfield onto the template's (across, along and up from each playfield), so it lands in the same place on the default cabinet.
- Sides count only if both walls have art along at least 70% of the length. The back counts only if its art spans at least 70% of the width and isn't black (average lightness over 0.025).

**Side walls**, first found wins:

1. the table's walls, transplanted;
2. the kit blade sheet (`PinCab_Blades`), if it passes the layout test;
3. blade strips from the table file (`VpxImages.PickBlade`: named for a blade or side wall, long and narrow unless it names its side; lit versions win over unlit);
4. plain dark wood.

**Back panel**, first found wins:

1. the table file's back panel picture (`VpxImages.PickBackPanel`: named back panel / back wall / backboard, 1.8–4.5 wide per tall, at least 400 px; not a VR room's walls);
2. the table's back board, transplanted;
3. its side art carried round the back, as on many real machines (`Cabinet.BackPanelArt`): its blade strip, or the left wall's part of its kit sheet, cut out and turned with `SideWallStrip`;
4. plain dark wood.

The apron and the template's instruction cards are hidden, since they'd show Medieval Madness's.

### Glass

Every cabinet gets a glass sheet. On a VR cabinet it lies along the side rails' tops, from the front rail's top edge to the back one's (`RealCabinet.RailTops`), 8 cm longer than the playfield run, at the rails' slope. A cabinet showing 3D toys (section 5) has its glass off: toys at the back stand taller than it.

## 5. 3D toys (Setup: Playfield depth → 3D toys)

An alternative to the height map (section 2), on by default (`AppSettings.LobbyTableToys`). Every cabinet in view shows the 3D primitives from its table standing on its playfield. Their lobby videos play flat, and no playfield gets a height map in this mode. Code: `VpxToys.cs` (Core), and `TableToys.cs`, `CabinetToys.cs` and `MainToys.cs` (lobby).

### Picking toys: `VpxCabinet.Toys`

- Visible 3D primitives with a picture or a material (metal rails, wire guides and brackets often have only a material, and are drawn in its colour), standing at least 5 mm up and at most 45 cm, inside the playfield's outline (with a small margin).
- Left out:
  - cabinet parts (`Pick`), and of the edge parts the default cabinet may copy onto its walls (`EdgePrims`), those that are only wall by the numbers the cabinet pass uses (`IsWallOnly`): 90% of their vertices in the outer bands; sides at most 3 cm deep, at least 2 cm high and along at least 70% of the playfield, the back corners counting towards both; a back board at least 10 cm high and a fifth of the width. Ramps, rails and screws that only reach the edge, and walls the cabinet wouldn't keep, stay toys: skipped here, they showed nowhere;
  - parts with thousands of vertices on a tiny footprint (over 5,000, and over 10,000 to a cm² of floor): high-poly posts, lock nuts and the like (Batman 66's posts are 25,000 each);
  - lightmaps (`LM_`);
  - parts named as the playfield, cabinet, room, glass, reflection or shadow (`NotToy`), matched as words so that "Mushroom" or "Hourglass" stay;
  - flat playfield-sized layers.
- Duplicates the script shows one at a time are dropped:
  - flipper-up poses (`BM_LeftFlipperUp`, `BM_FlipperLUp`);
  - `…Alt` options;
  - lit `…_on` copies beside the unlit one, and unlit `…off` copies beside the lit one (The Addams Family's `RGP9_GI1_5off`);
  - GI pairs (`…gioff` shown, `…gion` hidden until the script swaps them, Tales of the Arabian Nights's ramp and plastics): the lit copy is drawn, hidden or not. An `…off` part with no lit twin is kept, being the only copy;
  - animation frames (`BM_LeftSling1` to `4`: same stem and picture, same place within 1 cm). The lowest number is kept.
- The back board the cabinet takes out of a baked mesh (`BakedBackBoard`, `BM_Parts_BackBoard`) is cut out of the toys' copy too.
- Side walls baked into a mesh are cut out: faces flat on the playfield's left or right edge, at least 5 cm high and a tenth of its length. Joined faces that start at the table's back, reach 15 cm and stay in its back fifth are cut too, which is the wall's tall end. The cabinet draws the walls, and these showed through them.
- OpenEXR pictures are read with the `freeimage64.dll` that comes with VPX. Values above 0.8 are squeezed to fit. A lightmap whose picture can't be read is left out, and a bake with no lightmap is brightened by how dark its picture is.
- Normals that aren't finite become "up". Godot warned once per bad normal, and Die Hard Trilogy's `BM_BIPL` held the lobby for a second.
- VPX ramps are drawn from their drag points in their material's colour. A flat ramp with a picture is drawn with it, laid along the ramp or by table position as VPX does, see-through where the picture is.
- VPX walls give their flat tops, and their sides only when metal or picture-covered. Rubbers aren't included.
- Over `TableToysLoader.DefaultBudget` (1,700,000 vertices in all), a table gets none, and the log says so.
- Output is in playfield space: metres, centred on the playfield, y up, the playfield lying flat.

### Looks

- "Disable lighting" parts (all VPW `BM_` bakes) are drawn unshaded, like the video under them; the rest are lit by the room.
- VPX lights VPW bakes with lightmaps the lobby doesn't draw, so some are very dark. A table's bakes are brightened until the lightest texels they use reach a set level, at most 5 times (`VpxCabinet.BakeGain`). Tables with lightmaps drawn over their bakes are left alone.
- A picture's alpha counts only where the VPX material has opacity on, as in VPX. VPW's solid bakes have junk alpha, which cut holes in Fish Tales's apron and hid its wire ramps.
- Clear plastic is drawn at no less than 35%. VPX also shows the edges more opaque, which a flat alpha can't.
- Pictures are kept at up to 2048 px, or 1024 px when a table has more than 8 of them.

### Loading and showing

- **Reading:** read in the background, only once the ring has almost stopped. A read still waiting is dropped once its table is no longer in view.
- **Building:** done on the main thread a piece a frame (about 4 ms each: a picture or a surface, big meshes split into 60k-vertex pieces), and the toys are shown only once complete.
- **Placement:** `Cabinet.ShowToys` places them on the cabinet's playfield quad, from the table or default, tipped to its slope and stretched to its size as the video is.
- **Depth and glass:** while toys are shown, `SetPlayfieldDepth` keeps the video flat and the glass is off. Both come back when the toys go.
- Every cabinet in view shows toys (the side videos' angles: within 70° of where you look, kept until 85°), the selected one read and built first. Toys already read stay on show while the ring scrolls; new ones are read only once it has nearly stopped. Every table on show is kept in memory, and two more.

## Caches

Everything slow is read once and cached under `%APPDATA%\VrTableManager\vr-lobby\`:

- `cabinets\` holds the parsed cabinets;
- `pictures\` holds the pictures extracted from table files;
- `attract-audio\` holds attract-mode sound;
- `toys\` holds each table's 3D toys (`ToyCache`, `.toys` files named like the cabinets'). Each file is stamped with the table file's size and date and with the budget verdict, so a raised budget reads an over-budget table again. A table that can't be read is kept as having none. The folder is kept within **Space for 3D toys** (`AppSettings.LobbyToyCacheGb`, 0 = unlimited) by `ToyFiles.Prune`: the files used longest ago go first (a file's date is set when it's used). Setup's **CLEAR SAVED 3D TOYS** and the storage page's **Lobby 3D toys** clear it all, and My Tables' **MORE → My artwork → Clear saved 3D toys** clears one table's. PREPARE TABLES first deletes toys saved by an older version, then reads only while there's room.

**PREPARE TABLES** fills all of them ahead of time (`VrLobby/scripts/PrepareTables.cs`), the toys only when 3D toys is chosen (then without height maps) and up to their space. Height maps sit with each table's lobby video, as above.
