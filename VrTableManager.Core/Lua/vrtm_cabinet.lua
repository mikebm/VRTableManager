-- VR Table Manager: gives a Pinball FX table a cabinet in a headset. Installed by the app before each VR launch.
--
-- First choice is the game's own intro room cabinet, with the table's artwork: its mesh and materials are loaded
-- through the game's asset loader and put on new objects round the table. If that fails, a frame is built to the
-- same measurements. Only new objects are made, in the running game; they go when the table does. Each step is
-- logged on lines starting "VRTM cabinet:". It also logs what the game draws the DMD and backglass with
-- ("VRTM display:"), to put them on the backbox later.

local WAIT = 0.05 -- seconds on a table before the first look for its parts
local AGAIN, GIVE_UP = 0.1, 10.0 -- between looks while they aren't there yet, and when to stop

-- The intro room cabinet, in cm from the floor under its middle: its playfield slopes down towards the player,
-- and this point of it (near the middle) is what goes on the table's flat playfield.
local SLOPE = 4.0 -- degrees turned to level it; less than its 6.5 keeps the back rail and backbox higher
local INSIDE_Y, INSIDE_Z = 3.0, 83.0
local INSIDE_WIDE, INSIDE_LONG = 66.0, 126.0 -- the room between its walls
local WIDE, LONG, TOP = 76.0, 150.0, 192.0

local BODY = 34.0 -- cm of frame body under the playfield
local BOX_DEEP = 16.0

local done, level, since, next_look = false, nil, 0, 0
local lost_at -- since when the table script has said there is no table
local score_image -- the display image, found further down
-- Tables whose side panels stand up through the cabinet's rails: the height the panels are cut to, in cm above the
-- playfield. The liner measures 35 cm, which is no use for these.
local RAIL_HEIGHT = { HASBRO_My_Little_Pony = 31 }
-- Tables whose thin side wall panels are hidden altogether (none: the cabinet's lining is plain).
local HIDE_SIDE_PANELS = {}
local hide_panels = false
local native_placed = false -- the last cabinet was put where the table's own body is (the Williams tables)
local rail_top -- the height of the cabinet's side rails, in the world, when its inner part says
local dmd_since, dmd_next -- when the display image was first looked for, and when to look again
local window -- where the backbox's window is, once the cabinet is there

local function log(text)
    uevr.params.functions.log_info((tostring(text)):gsub("%%", "%%%%"))
end

-- Set by vrtm_inventory.lua when "Diagnostics" is ticked on Setup; it turns on the extra "dump" logging.
local function diagnostics()
    return VRTM_diagnostics == true
end

local function say(text)
    log("VRTM cabinet: " .. tostring(text))
end

local function try(get)
    local ok, value = pcall(get)
    if ok then
        return value
    end
    return nil
end

local function find(name)
    return uevr.api:find_uobject(name)
end

local function full_name(object)
    return try(function()
        return object:get_full_name()
    end) or ""
end

local function objects_of(class_name)
    local class = find(class_name)
    return class and class:get_objects_matching(false) or {}
end

local function parts_of(map, names)
    local found = {}
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component)
        if name:find(map, 1, true) then
            for _, wanted in ipairs(names) do
                if name:find(".PersistentLevel." .. wanted .. ".", 1, true) then
                    found[wanted] = component
                end
            end
        end
    end
    return found
end

-- Tables don't all name their parts alike: the first of each list that a table has.
local ALSO = {
    playfield_obj = { "coll_playfield", "playfield" },
    cabinet_frames = { "cabinet_metal" },
    outline = { "cabinet", "side_back_wall_HIGH", "coll_cabinet", "col_cabinet" },
}

local function named_parts(map)
    local wanted = { "cabinet", "cabinet_sidewall_left", "cabinet_sidewall_right", "cabinet_frames", "backbox",
        "playfield_obj", "sidewalls", "side_back_wall_HIGH", "coll_playfield", "playfield", "cabinet_metal",
        "coll_cabinet", "col_cabinet" }
    local parts = parts_of(map, wanted)
    for part, others in pairs(ALSO) do
        for _, other in ipairs(others) do
            parts[part] = parts[part] or parts[other]
        end
    end
    return parts
end

local function mesh_bounds(mesh)
    local bounds = try(function()
        return mesh:GetBounds()
    end) or try(function()
        return mesh.ExtendedBounds
    end)
    return bounds and bounds.Origin, bounds and bounds.BoxExtent
end

-- A component's box in the world: centre and half size, with its turn taken into account.
local function world_box(component)
    local origin, extent = mesh_bounds(component.StaticMesh)
    if not extent then
        return nil
    end
    local at = component:K2_GetComponentLocation()
    local turn = component:K2_GetComponentRotation()
    local scale = try(function()
        return component:K2_GetComponentScale()
    end) or { x = 1, y = 1, z = 1 }
    local sp, cp = math.sin(math.rad(turn.x)), math.cos(math.rad(turn.x))
    local sy, cy = math.sin(math.rad(turn.y)), math.cos(math.rad(turn.y))
    local sr, cr = math.sin(math.rad(turn.z)), math.cos(math.rad(turn.z))
    local axes = {
        { cp * cy, cp * sy, sp },
        { sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp },
        { -(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp },
    }
    local from = { origin.x * scale.x, origin.y * scale.y, origin.z * scale.z }
    local half = { extent.x * scale.x, extent.y * scale.y, extent.z * scale.z }
    local centre, size = { at.x, at.y, at.z }, { 0, 0, 0 }
    for i = 1, 3 do
        for j = 1, 3 do
            centre[i] = centre[i] + axes[j][i] * from[j]
            size[i] = size[i] + math.abs(axes[j][i]) * half[j]
        end
    end
    return { x = centre[1], y = centre[2], z = centre[3], ex = size[1], ey = size[2], ez = size[3] }
end

local function material_of(component)
    return component and try(function()
        return component:GetMaterial(0)
    end)
end

-- Loads a game asset by path ("/Game/Folder/Asset", and the object's name when it isn't the asset's). The game
-- is asked every time: it unloads assets between tables, and a looked-up one can be left over from before.
local function load(kind, path, object)
    local name = object or path:match("[^/]+$")
    local whole = path .. "." .. name
    local found
    local ok, problem = pcall(function()
        local data = StructObject.new(find("ScriptStruct /Script/CoreUObject.AssetData"))
        -- Which of these exist depends on the engine's version.
        pcall(function() data.ObjectPath = whole end)
        data.PackageName = path
        data.AssetName = name
        local helpers = find("Class /Script/AssetRegistry.AssetRegistryHelpers"):get_class_default_object()
        found = helpers:GetAsset(data)
    end)
    if not ok then
        say("loading " .. whole .. " failed: " .. tostring(problem))
    end
    found = found or find(kind .. " " .. whole)
    say((found and "loaded " or "could not load ") .. whole)
    return found
end

-- The intro cabinet has a glass top, which would lie across the real table: a material that draws nothing
-- takes its place.
local function clear(component, index, glass)
    local see_through = load("Material", "/Engine/EngineMaterials/Widget3DPassThrough_Translucent")
    local ok, problem = pcall(function()
        local made = component:CreateDynamicMaterialInstance(index, see_through or glass, "None")
        if see_through then
            local nothing = StructObject.new(find("ScriptStruct /Script/CoreUObject.LinearColor"))
            made:SetVectorParameterValue("TintColorAndOpacity", nothing)
        else
            made:SetScalarParameterValue("Opacity", 0.0)
        end
    end)
    say(ok and "cleared the glass" or "the glass stayed: " .. tostring(problem))
end

local function spawn(mesh, materials, at, scale, yaw, roll, glass)
    local world = uevr.api:get_engine().GameViewport.World
    local statics = find("Class /Script/Engine.GameplayStatics"):get_class_default_object()
    local transform = StructObject.new(find("ScriptStruct /Script/CoreUObject.Transform"))
    transform.Translation = Vector3f.new(at[1], at[2], at[3])
    if roll and roll ~= 0 then
        -- A turn about the engine's x axis: the table's width.
        transform.Rotation.X = -math.sin(math.rad(roll) / 2)
        transform.Rotation.W = math.cos(math.rad(roll) / 2)
    else
        transform.Rotation.Z = math.sin(math.rad(yaw or 0) / 2)
        transform.Rotation.W = math.cos(math.rad(yaw or 0) / 2)
    end
    transform.Scale3D = Vector3f.new(scale[1], scale[2], scale[3])

    local actor = statics:BeginDeferredActorSpawnFromClass(world, find("Class /Script/Engine.StaticMeshActor"),
        transform, 1, nil)
    if not actor then
        return false
    end
    local component = actor.StaticMeshComponent
    component:SetMobility(2) -- movable, or the mesh can't be set
    component:SetStaticMesh(mesh)
    for index, material in pairs(materials or {}) do
        if (glass and glass[index]) or full_name(material):find("Glass", 1, true) then
            clear(component, index - 1, material)
        else
            component:SetMaterial(index - 1, material)
        end
    end
    -- Nothing new may get in the ball's way.
    try(function()
        component:SetCollisionEnabled(0)
    end)
    statics:FinishSpawningActor(actor, transform)
    return true, component
end

-- Where the cabinet's surface is at a point, looking from the player towards the backbox: a line is traced against the
-- cabinet. Nil when the game won't trace (it is then only a guess).
local function surface_y(component, at)
    local library = find("Class /Script/Engine.KismetSystemLibrary"):get_class_default_object()
    local hit = StructObject.new(find("ScriptStruct /Script/Engine.HitResult"))
    local color = StructObject.new(find("ScriptStruct /Script/CoreUObject.LinearColor"))
    local world = uevr.api:get_engine().GameViewport.World
    -- Collision is off on the copy (nothing may get in the ball's way): on, blocking everything, for the trace only.
    try(function() component:SetCollisionEnabled(3) end)
    try(function() component:SetCollisionResponseToAllChannels(2) end)
    local mode = try(function() return component:GetCollisionEnabled() end)
    local flag = try(function() return component.StaticMesh.BodySetup.CollisionTraceFlag end)
    say("the cabinet's collision is " .. tostring(mode) .. ", its trace flag " .. tostring(flag))
    local ok, problem = pcall(function()
        library:LineTraceSingle(world, Vector3f.new(at.x, at.y + 30, at.z), Vector3f.new(at.x, at.y - 40, at.z), 0, true,
            {}, 0, hit, false, color, color, 0.0)
    end)
    try(function() component:SetCollisionEnabled(0) end)
    if not ok then
        say("tracing the backbox failed: " .. tostring(problem))
        return nil
    end
    local blocked = try(function() return hit.bBlockingHit end)
    local place = try(function() return hit.Location end)
    local y = place and (try(function() return place.y end) or try(function() return place.Y end))
    if diagnostics() then
        say("traced the backbox: hit " .. tostring(blocked) .. " at y " .. tostring(y) .. ", the DMD was to be at " ..
        string.format("%.1f", at.y))
    end
    return blocked and y or nil
end

-- The cabinet part of an intro room blueprint: the component holding its outer mesh.
local function template(folder)
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component)
        if name:find(folder, 1, true) and name:find("Cabinet[%w_]*_GEN_VARIABLE$")
            and not name:find("Inside", 1, true) and not name:find("Lamps", 1, true) then
            return component
        end
    end
    return nil
end

-- A cabinet actor's outer mesh: its parts are logged, as their names differ between cabinets.
local function shell_of(actor)
    local owner, found, exact, listed = full_name(actor), nil, false, {}
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        if try(function() return full_name(component:get_outer()) end) == owner then
            local name = try(function() return component:get_fname():to_string() end) or "?"
            local mesh = try(function() return component.StaticMesh end)
            listed[#listed + 1] = name .. " = " .. full_name(mesh)
            -- The liner inside is spelt "Inside" or "inside", depending on the table.
            local lower = name:lower()
            if mesh and not lower:find("inside") and not lower:find("lamps") and not lower:find("playfield")
                and not exact and (not found or name:find("Cabinet")) then
                found, exact = component, name == "Cabinet"
            end
        end
    end
    return try(function() return actor.CabinetMesh.StaticMesh and actor.CabinetMesh end) or found, listed
end

local function materials_of(component)
    local materials, named, artwork = {}, {}, false
    local count = try(function() return component:GetNumMaterials() end) or 0
    for index = 1, count do
        materials[index] = try(function() return component:GetMaterial(index - 1) end)
        local parent = try(function() return materials[index].Parent end)
        named[index] = full_name(materials[index]) .. " " .. (parent and full_name(parent) or "")
        -- A material made while the game runs: where a table's artwork goes.
        artwork = artwork or named[index]:find("MaterialInstanceDynamic", 1, true) ~= nil
            or named[index]:find("/Game/Tables/", 1, true) ~= nil
    end
    return materials, named, artwork
end

-- The inner part of a dressed cabinet (its "CabinetInside" mesh, which wraps the playfield): box in the cabinet's own
-- coordinates. Nil when there is none.
local function inside_box(live)
    local owner = live and try(function() return live:GetOwner() end)
    -- The name without its class in front.
    local prefix = owner and full_name(owner):match("^%S+ (.+)$")
    if not prefix or prefix == "" then
        return nil
    end
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component):lower()
        if name:find(prefix:lower(), 1, true) and name:find("cabinetinside", 1, true) and not name:find("lamp", 1, true) then
            local origin, extent = mesh_bounds(component.StaticMesh)
            if origin and extent then
                return { origin = origin, extent = extent }
            end
        end
    end
    return nil
end

-- The intro room's cabinet round the table: the table's own if its blueprint loads, else the plain one.
local function intro_cabinet(game_folder, playfield, walls, live, bodies)
    local mesh, materials, from
    local glass = {}
    local dressed_mesh = live and try(function() return live.StaticMesh end)
    -- The blueprint is only for when the manager gave nothing: looking for one that isn't there is slow.
    if game_folder and not dressed_mesh then
        local folder = "/Game/Tables/" .. game_folder .. "/Cabinet/"
        load("BlueprintGeneratedClass", folder .. "BP_Cabinet_" .. game_folder,
            "BP_Cabinet_" .. game_folder .. "_C")
        local part = template(folder)
        mesh = part and try(function() return part.StaticMesh end)
        if mesh then
            from = full_name(part)
            materials = {}
            local count = try(function() return part:GetNumMaterials() end) or 0
            for index = 1, count do
                materials[index] = try(function() return part:GetMaterial(index - 1) end)
                say("material " .. index .. " " .. full_name(materials[index]))
            end
        end
    end
    for index, material in pairs(materials or {}) do
        glass[index] = full_name(material):find("Glass", 1, true) ~= nil
    end
    if dressed_mesh then
        mesh, from = dressed_mesh, "the dressed " .. full_name(live)
        local named
        materials, named = materials_of(live)
        for index, line in ipairs(named) do
            glass[index] = glass[index] or line:find("Glass", 1, true) ~= nil
        end
    end
    if not mesh then
        mesh = load("StaticMesh", "/Game/PlayRoom/Meshes/S_MyTablesPinballCab")
        from = "the plain intro cabinet"
    end
    if not mesh then
        return false
    end
    -- A table with a cabinet shape of its own: where the inside of the intro cabinet is, scaled to this one's size.
    local inside_y, inside_z, inside_wide, inside_long, window_along, window_up = INSIDE_Y, INSIDE_Z, INSIDE_WIDE,
        INSIDE_LONG, 49.4, 130.0
    local nudge = 0 -- a different cabinet shape may hide the DMD inside its backbox: it is brought this far forward
local origin, extent = mesh_bounds(mesh)
    if extent and origin then
        say(string.format("the cabinet mesh is %.0f x %.0f x %.0f, middle at %.0f, %.0f, %.0f", extent.x * 2,
            extent.y * 2, extent.z * 2, origin.x, origin.y, origin.z))
        local across, lengthwise = extent.x / 38.0, extent.y / 75.0
        if math.abs(across - 1) > 0.03 or math.abs(lengthwise - 1) > 0.03 then
            inside_y, inside_z = INSIDE_Y + (origin.y - 4.0), INSIDE_Z + (origin.z - 96.0)
            inside_wide, inside_long = INSIDE_WIDE * across, INSIDE_LONG * lengthwise
            own_shape = true
            window_along, window_up = 49.4 * lengthwise, 130.0 + (origin.z - 96.0)
            -- Only a clearly wider cabinet (Doom's): on the others the DMD is already where the window is.
            if across > 1.06 or extent.y * 2 > 155 then
                -- Doom, Skyrim and Fallout come in one pack: the same panel depth.
                nudge = 5.5
            end
        end
    end
    -- Stretched to take the table's own walls, which are a little wider and longer than the intro cabinet's.
    local wide, long = 1.0, 1.0
    local middle = playfield
    -- Older Williams tables have a smaller playfield (about 52 x 106 cm, not 64 x 126): the cabinet follows it.
    if playfield.ex and playfield.ey then
        wide = math.max(0.75, math.min(1.1, (playfield.ex * 2 + 2) / inside_wide))
        long = math.max(0.8, math.min(1.25, playfield.ey * 2 / inside_long))
    end
    if walls then
        wide = walls.wide and math.max(0.95, (walls.wide + 4) / inside_wide) or wide
        long = math.max(0.8, (walls.ey * 2 + 3) / inside_long)
        -- A wall part that takes in the backbox would stretch the cabinet well past the playfield.
        if playfield.ey then
            long = math.min(long, playfield.ey * 2 / inside_long * 1.2)
        end
        middle = { x = walls.x or playfield.x, y = walls.y }
    end
    -- A cabinet of its own shape was made for this table: it is not stretched (Skyrim's walls cut through it when it was).
    if own_shape then
        wide, long = 0.98, 1.03 -- as Doom's fitted (0.97 x 1.03), which looked right
    end
    local turn = math.rad(SLOPE)
    local at = {
        middle.x,
        middle.y - (inside_y * long * math.cos(turn) - inside_z * math.sin(turn)),
        playfield.z - inside_z * math.cos(turn) - 0.35, -- high enough to hide the table's own rails
    }
    -- A table that carries a cabinet body of this mesh's size (the Williams tables) has it as made: same size, same
    -- place, no slope, with the artwork on it.
    local spot, size, roll = at, { wide, long, 1 }, -SLOPE
    local native = false
    native_placed = false
    if origin and extent and live then
        for _, body in ipairs(bodies or {}) do
            if math.abs(body.ex - extent.x) < extent.x * 0.12 and math.abs(body.ey - extent.y) < extent.y * 0.12
                and math.abs(body.ez - extent.z) < extent.z * 0.12 then
                -- Centred on the body across and along; floors level (the dressed mesh can be taller than the body).
                spot = { body.x - origin.x, body.y - origin.y, body.z - body.ez - (origin.z - extent.z) }
                size, roll, native = { 1, 1, 1 }, 0, true
                native_placed = true
                say("the table's own cabinet body is this mesh's size: placed where the body is")
                break
            end
        end
    end
    -- A cabinet made for the table: its inner part is lined up with the table's walls, when the first fit misses them.
    if own_shape and not native and walls and live then
        local inner = try(function() return inside_box(live) end)
        if inner and inner.extent.y > 20 then
            local lengthwise = math.max(0.97, math.min(1.06, walls.ey / inner.extent.y))
            local x, y = (walls.x or playfield.x) - inner.origin.x, walls.y - inner.origin.y * lengthwise
            say(string.format("the cabinet's inner part is %.0f x %.0f, middle %.1f, %.1f; the walls are %.0f long, middle %.1f, %.1f",
                inner.extent.x * 2, inner.extent.y * 2, inner.origin.x, inner.origin.y, walls.ey * 2, walls.x or playfield.x, walls.y))
            if math.abs(y - spot[2]) > 1.5 or math.abs(lengthwise - long) > 0.04 then
                spot = { x, y, spot[3] }
                size, wide, long = { 1, lengthwise, 1 }, 1, lengthwise
                at = spot
                say(string.format("lined the cabinet up with the walls: at %.1f, %.1f, stretched 1 x %.2f", x, y, lengthwise))
            end
        end
    end
    hide_panels = HIDE_SIDE_PANELS[game_folder or ""] == true
    rail_top = nil
    do
        local liner = live and try(function() return inside_box(live) end)
        if liner then
            rail_top = spot[3] + liner.origin.z + liner.extent.z
            if RAIL_HEIGHT[game_folder or ""] then
                rail_top = playfield.z + RAIL_HEIGHT[game_folder]
            end
            say(string.format("the cabinet's side rails are %.0f cm above the playfield", rail_top - playfield.z))
        end
    end
    local spawned, cabinet = spawn(mesh, materials, spot, size, 0, roll, glass)
    if not spawned then
        return false
    end
    -- The window's middle on the cabinet: along it, and up it.
    local along, up = -window_along * long, window_up
    window = {
        x = at[1] - 0.1,
        y = at[2] + along * math.cos(turn) - up * math.sin(turn) + nudge,
        z = at[3] + up * math.cos(turn) + along * math.sin(turn),
    }
    if nudge > 0 then
        window.z = window.z + 4.0 -- the guessed height sat low on Doom's panel
    end
    -- On a cabinet of another shape the DMD is put just in front of the backbox panel, where a trace finds it.
    if nudge > 0 and cabinet then
        local face = try(function() return surface_y(cabinet, window) end)
        if face and face > window.y - 12 and face < window.y + 30 then
            window.y = face + 0.8
            say(string.format("the DMD is put in front of the panel, at y %.1f", window.y))
        end
    end
    -- Such a table draws its own DMD in its backbox: a second one would double it.
    if native then
        window = nil
        say("the table's own DMD is used")
    end
    say(string.format("placed %s at %.0f, %.0f, %.0f, stretched %.2f x %.2f", from, at[1], at[2], at[3], wide, long))
    return true
end

local made, wanted = 0, 0

-- A box `wide` x `deep` x `tall` cm with its middle at x, y, z.
local function box(with, material, x, y, z, wide, deep, tall)
    wanted = wanted + 1
    local ok
    if with.cube then
        ok = spawn(with.cube, { material }, { x, y, z }, { wide / 100, deep / 100, tall / 100 })
    elseif with.round then
        ok = spawn(with.round, { material }, { x, y, z }, { wide / 100, deep / 100, tall / 100 })
    end
    if ok then
        made = made + 1
    end
end

local function frame(parts, playfield, head)
    local wall = parts.cabinet_sidewall_left or parts.cabinet_sidewall_right
    local with = {
        cube = load("StaticMesh", "/Engine/BasicShapes/Cube"),
        round = load("StaticMesh", "/Engine/BasicShapes/Cylinder"),
    }
    local skin = material_of(wall) or material_of(parts.cabinet)
    local metal = material_of(parts.cabinet_frames) or skin

    made, wanted = 0, 0
    local floor = playfield.z - INSIDE_Z
    local top = playfield.z - 1.0 -- just under the playfield
    local x, y = playfield.x, playfield.y
    local half_wide, half_long = WIDE / 2, LONG / 2
    box(with, skin, x - half_wide + 1, y, top - BODY / 2, 2, LONG, BODY)
    box(with, skin, x + half_wide - 1, y, top - BODY / 2, 2, LONG, BODY)
    box(with, skin, x, y + half_long - 1, top - BODY / 2, WIDE, 2, BODY)
    box(with, skin, x, y - half_long + 1, top - BODY / 2, WIDE, 2, BODY)
    for _, side in ipairs({ -1, 1 }) do
        for _, finish in ipairs({ -1, 1 }) do
            box(with, metal, x + side * (half_wide - 4), y + finish * (half_long - 5), (top - BODY + floor) / 2,
                6, 6, top - BODY - floor)
        end
    end
    -- The backbox stands behind the speaker panel, from the panel's top to the intro cabinet's height.
    local base = head and head.z + head.ez or playfield.z + 45
    local back = (head and head.y or y - half_long + BOX_DEEP / 2) - BOX_DEEP / 2
    box(with, metal, x, back, (base + floor + TOP) / 2, WIDE, BOX_DEEP, floor + TOP - base)
    say(string.format("built a frame, %d of %d parts", made, wanted))
end

-- The intro room's cabinet manager puts a table's artwork on its cabinet. One is made on the table, out of
-- sight below it, and asked for this table; the cabinet it dresses is then copied to the table.
local asking -- { manager, since, deadline, seen }

local function out_of_sight(actor)
    try(function() actor:SetActorHiddenInGame(true) end)
    try(function() actor:SetActorEnableCollision(false) end)
end

local function ask_manager(table_id)
    local class = load("BlueprintGeneratedClass", "/Game/PlayRoom/CabinetManager/BP_CabinetManager",
        "BP_CabinetManager_C")
    if not class then
        return nil
    end
    local statics = find("Class /Script/Engine.GameplayStatics"):get_class_default_object()
    local transform = StructObject.new(find("ScriptStruct /Script/CoreUObject.Transform"))
    transform.Translation = Vector3f.new(0, 0, -5000)
    transform.Rotation.W = 1.0
    transform.Scale3D = Vector3f.new(1, 1, 1)
    local world = uevr.api:get_engine().GameViewport.World
    local manager = statics:BeginDeferredActorSpawnFromClass(world, class, transform, 1, nil)
    if not manager then
        return nil
    end
    statics:FinishSpawningActor(manager, transform)
    out_of_sight(manager)

    -- What the function takes, in case it isn't just the table's number.
    if diagnostics() then
    local takes = try(function()
        local property = manager:get_class():find_function("SetCabinetByTableID"):get_child_properties()
        local all = {}
        while property and #all < 8 do
            all[#all + 1] = property:get_fname():to_string() .. " : " .. property:get_class():get_fname():to_string()
            property = property:get_next()
        end
        return table.concat(all, ", ")
    end)
    say("the manager's SetCabinetByTableID takes " .. tostring(takes))
    end
    -- true: don't save it as the player's choice. Pinball M has no such function: the manager is removed again.
    if not pcall(function() manager:SetCabinetByTableID(table_id, true) end) then
        say("this game's cabinet manager has no SetCabinetByTableID")
        try(function() manager:K2_DestroyActor() end)
        return false
    end
    return manager
end

-- What the game keeps about a table's cabinet (the data the menu room fits a playfield into its cabinet with):
-- every property of an object and its value where that can be read, logged as "VRTM cabinet data:".
local function value_text(value)
    if type(value) ~= "userdata" then
        return tostring(value)
    end
    local x = try(function() return value.x end) or try(function() return value.X end)
    if x then
        local y = try(function() return value.y end) or try(function() return value.Y end)
        local z = try(function() return value.z end) or try(function() return value.Z end)
        return string.format("(%s, %s, %s)", tostring(x), tostring(y), tostring(z))
    end
    for _, field in ipairs({ "Translation", "Location", "Scale3D", "Scale" }) do
        local inner = try(function() return value[field] end)
        if inner then
            return field .. " " .. value_text(inner)
        end
    end
    local name = full_name(value)
    return name ~= "" and name or "a struct"
end

local function dump_properties(object, label)
    if not object then
        log("VRTM cabinet data: " .. label .. " is missing")
        return
    end
    log("VRTM cabinet data: " .. label .. " = " .. full_name(object))
    local class, lines = try(function() return object:get_class() end), 0
    while class and lines < 120 do
        local of = try(function() return class:get_fname():to_string() end) or "?"
        if of == "Actor" or of == "Object" or of == "DataAsset" or of == "PrimaryDataAsset" then
            break
        end
        local property = try(function() return class:get_child_properties() end)
        while property and lines < 120 do
            lines = lines + 1
            local field = property:get_fname():to_string()
            local kind = try(function() return property:get_class():get_fname():to_string() end) or "?"
            local value = try(function() return object[field] end)
            log(string.format("VRTM cabinet data:   %s.%s : %s %s", of, field, kind,
                value ~= nil and value_text(value) or ""))
            property = try(function() return property:get_next() end)
        end
        class = try(function() return class:get_super_struct() end)
    end
end

-- Where each part of a cabinet actor sits on it, and how big.
local function dump_parts(actor)
    local owner = full_name(actor)
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        if try(function() return full_name(component:get_outer()) end) == owner then
            local mesh = try(function() return component.StaticMesh end)
            local own_shape = false -- a cabinet made for this table, not the intro room one
    local origin, extent = mesh_bounds(mesh)
            log(string.format("VRTM cabinet data: part %s at %s scale %s mesh %s half %s",
                try(function() return component:get_fname():to_string() end) or "?",
                value_text(try(function() return component.RelativeLocation end)),
                value_text(try(function() return component.RelativeScale3D end)),
                full_name(mesh), extent and value_text(extent) or "?"))
        end
    end
end

-- The dressed cabinet's mesh, once the manager has had time to load it: nil while still waiting, false if
-- there is none.
local function dressed()
    local custom = try(function() return asking.manager.CustomCabinet end)
    local plain = try(function() return asking.manager.DefaultCabinet end)
    for _, actor in pairs({ custom, plain }) do
        out_of_sight(actor)
    end
    local now, late = os.clock(), false
    late = now > asking.deadline
    if custom then
        asking.seen = asking.seen or now
    end
    if not custom and not late then
        return nil
    end
    -- Looking at the cabinet's parts scans every mesh in the game: not every frame.
    if not late and asking.next and now < asking.next then
        return nil
    end
    asking.next = now + 0.25
    local actor = custom or plain
    if not actor then
        return false
    end
    local component, listed = shell_of(actor)
    local artwork = component and select(3, materials_of(component))
    -- A few seconds more for the artwork once the cabinet is there.
    if not artwork and not late and now - (asking.seen or now) < 3.0 then
        return nil
    end
    say("the manager made " .. full_name(actor) .. (artwork and ", with artwork" or ", no artwork seen"))
    if diagnostics() then
    try(function() dump_properties(try(function() return asking.manager.CabinetActorData end), "the manager's data") end)
    try(function() dump_properties(try(function() return actor.CabinetActorData end), "the cabinet's data") end)
    try(function() dump_parts(actor) end)
    try(function() dump_parts(plain) end)
    end
    if diagnostics() then
    for _, line in ipairs(listed) do
        say("  part " .. line)
    end
    if component then
        for index, line in ipairs(select(2, materials_of(component))) do
            say("  dressed material " .. index .. " " .. line)
        end
    end
    end
    return component or false
end

-- Which of the table's own walls show. The table draws its sides twice (textured panels inside the walls of
-- its "cabinet" part), so the outer walls are hidden.
local SIDES = {
    { "all of the table's walls", {} },
    { "no side panels", { "cabinet_sidewall_left", "cabinet_sidewall_right" } },
    { "no outer walls", { "cabinet" } },
    { "neither", { "cabinet", "cabinet_sidewall_left", "cabinet_sidewall_right" } },
}
local WINDOW_WIDE, WINDOW_TALL = 33.0, 8.3 -- cm
local TIMES = 2 -- the display is the image's top left quarter
local tall_times = 1 -- a table whose display window is taller than the usual one: Skyrim's is twice as tall
local full_image -- the image's width over height when the whole image is the display (a render target), else nil
local test_screen -- Diagnostics: the 1920x1080 render target is shown instead, to see what it holds
local moved_right, moved_up, size, adjusting, centre = 0.0, 0.0, 1.0, false, nil
local surface

-- Where the surface goes and how big: the window's top left corner stays put as it's sized.
local function surface_place()
    if full_image then
        -- The whole image is the display: it fills the window.
        local tall, wide = WINDOW_TALL * size * tall_times, WINDOW_WIDE * size
        if test_screen then
            tall = wide * 9 / 16
        end
        local right, down = moved_right, -moved_up
        return Vector3f.new(centre.x + right, centre.y + down * math.sin(math.rad(SLOPE)), centre.z - down),
            Vector3f.new(wide / 100.0, tall / 100.0, 1.0)
    end
    local wide, tall = WINDOW_WIDE * size, WINDOW_TALL * size * tall_times
    local right = moved_right - WINDOW_WIDE / 2 + wide * TIMES / 2
    local down = -moved_up - WINDOW_TALL / 2 + tall * TIMES / 2
    return Vector3f.new(centre.x + right, centre.y + down * math.sin(math.rad(SLOPE)), centre.z - down),
        Vector3f.new(wide * TIMES / 100.0, tall * TIMES / 100.0, 1.0)
end

local function move_surface()
    local location, scale = surface_place()
    local ok, problem = pcall(function()
        surface:K2_SetActorLocation(location, false, StructObject.new(find("ScriptStruct /Script/Engine.HitResult")),
            true)
        surface:SetActorScale3D(scale)
    end)
    if not ok then
        log("VRTM dmd: couldn't move it: " .. tostring(problem))
    end
end

local sides, shown_parts, pressed = 3, nil, false -- starts with the textured side panels only

local function show_sides()
    if not shown_parts then
        return
    end
    local hidden = {}
    for _, name in ipairs(SIDES[sides][2]) do
        hidden[name] = true
    end
    for _, name in ipairs({ "cabinet", "cabinet_sidewall_left", "cabinet_sidewall_right" }) do
        try(function() shown_parts[name]:SetVisibility(not hidden[name], false) end)
    end
end

local pull = { x = 0, y = 0, grow = 0 } -- the sticks, while adjusting

uevr.sdk.callbacks.on_xinput_get_state(function(retval, user_index, state)
    if user_index ~= 0 then
        return
    end
    local Y = 0x8000
    local pad = state.Gamepad
    -- With Back held, Y is the camera script's.
    local now = shown_parts ~= nil and (pad.wButtons & Y) ~= 0 and (pad.wButtons & 0x0020) == 0
    if now and not pressed and surface then
        adjusting = not adjusting
        log(string.format("VRTM dmd: %s, right %.1f, up %.1f, size %.2f", adjusting and "adjusting" or "kept",
            moved_right, moved_up, size))
    end
    pressed = now
    if now then
        -- The game uses Y to change its camera view, which the steady camera overrules anyway.
        pad.wButtons = pad.wButtons & ~Y
    end
    if adjusting then
        local function axis(value)
            value = (value or 0) / 32767
            return math.abs(value) > 0.3 and value or 0
        end
        pull.x, pull.y, pull.grow = axis(pad.sThumbRX), axis(pad.sThumbRY), axis(pad.sThumbLY)
        pad.sThumbRX, pad.sThumbRY, pad.sThumbLX, pad.sThumbLY, pad.wButtons = 0, 0, 0, 0, 0
    end
end)

local last_tick = 0
uevr.sdk.callbacks.on_pre_engine_tick(function()
    local now = os.clock()
    local step = math.min(now - last_tick, 0.1)
    last_tick = now
    if adjusting and surface and (pull.x ~= 0 or pull.y ~= 0 or pull.grow ~= 0) then
        moved_right = moved_right + pull.x * 8.0 * step -- cm a second
        moved_up = moved_up + pull.y * 8.0 * step
        size = math.max(0.5, math.min(2.0, size + pull.grow * 0.3 * step))
        move_surface()
    end
end)

-- A table whose playfield goes by none of those names (Doom's, say): its playfield and side walls are found
-- by their shape instead. Every table's playfield is about 64 cm by 126. Visible parts are preferred over
-- the ones only the ball touches ("coll...").
local function find_by_shape(map, parts)
    local found = {}
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component)
        local part = name:find(map, 1, true) and name:match("%.PersistentLevel%.([^%.]+)%.")
        part = part and part:lower()
        if part and (part:find("playfield") or (part:find("side_?wall") and not part:find("top"))) then
            local box = try(function() return world_box(component) end)
            local kind
            if box and part:find("playfield") then
                if box.ex > 25 and box.ex < 40 and box.ey > 50 and box.ey < 75 and box.ez < 3 then
                    kind = "playfield_obj"
                end
            elseif box and box.ey > 40 and box.ex < 8 and math.abs(box.x) > 20 then
                kind = box.x < 0 and "cabinet_sidewall_left" or "cabinet_sidewall_right"
            end
            local rank = (part:find("^coll?_") or part:find("collision")) and 1 or 2
            if kind and (not found[kind] or rank > found[kind]) then
                found[kind], parts[kind] = rank, component
            end
        end
    end
    parts.outline = parts.outline or parts.cabinet_sidewall_left
end

-- The long parts of a table, with where they are: its own rails are among them, and tables name them
-- differently ("VRTM long part:").
local function list_long_parts(map)
    local count = 0
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component)
        local box = count < 80 and name:find(map, 1, true) and name:find(".PersistentLevel.", 1, true)
            and try(function() return world_box(component) end)
        if box and box.ey > 30 then
            count = count + 1
            log(string.format("VRTM long part: %s at %.0f, %.0f, %.0f half %.0f, %.0f, %.0f",
                name:match("%.PersistentLevel%.(.*)$") or name, box.x, box.y, box.z, box.ex, box.ey, box.ez))
        end
    end
end

-- A table's own top rails stick out of the front of the cabinet: "cabinet_frame" on Epic Quest,
-- "metal_sidewall_top_5" on Star Wars.
local function own_body(name)
    if name:find("topper", 1, true) or name:find("inside", 1, true) or name:find("lamp", 1, true) then
        return false
    end
    -- The rails, and the cabinet body some tables carry ("pinball_cab", "S_Taxi_Cabinet"), which the intro cabinet
    -- takes the place of. Side panels, the inside, lamps, collision and scenery stay.
    for _, pattern in ipairs({ "cabinet_frame", "sidewall_top", "^cabinet_metal", "^pinball_cab", "^aapinball_cab",
        "^obj_cabinet$", "^obj_cabinet_metal", "^whitewcabinet", "^sm_merged_cabinet", "^s_%w+_cabinet", "^s_cabinetmanor_", "backbox", "back_box", "backglass" }) do
        if name:find(pattern) then
            return true
        end
    end
    return false
end

local function body_boxes(map)
    local boxes = {}
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component)
        local part = name:find(map, 1, true) and name:match("%.PersistentLevel%.([^%.]+)%.")
        if part and own_body(part:lower()) then
            local box = try(function() return world_box(component) end)
            if box and box.ez > 20 then
                boxes[#boxes + 1] = box
            end
        end
    end
    return boxes
end

local function hide_rails(map)
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component)
        local part = name:find(map, 1, true) and name:match("%.PersistentLevel%.([^%.]+)%.")
        if part and own_body(part:lower()) then
            try(function() component:SetVisibility(false, false) end)
            say("hid " .. part)
        end
    end
end

-- Flat parts of a table (an apron, the art on its sides, a fence) can reach past the front of the cabinet. Each is
-- cut short at the front by scaling it along the table, its back end staying where it is.
-- Which of a component's own axes (1 to 3) run along the world's y (the table's length) and z (up).
local function own_axes(component)
    local turn = component:K2_GetComponentRotation()
    local sp, cp = math.sin(math.rad(turn.x)), math.cos(math.rad(turn.x))
    local sy, cy = math.sin(math.rad(turn.y)), math.cos(math.rad(turn.y))
    local sr, cr = math.sin(math.rad(turn.z)), math.cos(math.rad(turn.z))
    local axes = {
        { cp * cy, cp * sy, sp },
        { sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp },
        { -(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp },
    }
    local along, up = 1, 1
    for j = 1, 3 do
        if math.abs(axes[j][2]) > math.abs(axes[along][2]) then along = j end
        if math.abs(axes[j][3]) > math.abs(axes[up][3]) then up = j end
    end
    return along, up
end

local TRIM_SKIP = { "coll", "env", "sensor", "aura", "sky", "capture", "backwall", "cabinet_metal" }

local function trim_front(map, limit, floor_z)
    local blank = StructObject.new(find("ScriptStruct /Script/Engine.HitResult"))
    local listed = 0
    for _, component in ipairs(objects_of("Class /Script/Engine.StaticMeshComponent")) do
        local name = full_name(component)
        local part = name:find(map, 1, true) and name:match("%.PersistentLevel%.([^%.]+)%.")
        local lower = part and part:lower()
        local skip = not lower
        for _, word in ipairs(TRIM_SKIP) do
            skip = skip or lower:find(word, 1, true) ~= nil
        end
        local box = not skip and try(function() return world_box(component) end)
        -- Small decorations past the cabinet's front (the flowers on My Little Pony) are hidden.
        if box and box.y - box.ey > limit + 1 and box.y - box.ey < limit + 25 and math.abs(box.x) < 45
            and box.z > floor_z - 10 and box.z < floor_z + 40 and box.ey < 20 and not lower:find("cabinet", 1, true) then
            pcall(function() component:SetVisibility(false, false) end)
            say(string.format("hid %s past the front (%.0f, %.0f, %.0f)", part, box.x, box.y, box.z))
            box = nil
        end
        -- For finding what sticks up behind the cabinet (Trolls).
        if box and box.z + box.ez > floor_z + 35 and box.ez < 80 and math.abs(box.x) < 60 and listed < 40 and diagnostics() then
            listed = listed + 1
            say(string.format("tall part: %s at %.0f, %.0f, %.0f half %.0f, %.0f, %.0f", part, box.x, box.y, box.z, box.ex, box.ey, box.ez))
        end
        if hide_panels and box and box.ex < 8 and box.ey > 40 and lower:find("sidewall", 1, true) then
            pcall(function() component:SetVisibility(false, false) end)
            say("hid the side panel " .. part)
            box = nil
        end
        local tall = rail_top and box and rail_top - floor_z > 5 and rail_top - floor_z < 40 and box.z + box.ez > rail_top + 1
        if box and box.ey > 20 and box.ez < 20 and (box.y + box.ey > limit + 3 or tall) then
            local back = box.y - box.ey
            local keep = box.y + box.ey > limit + 3 and (limit - back) / (box.ey * 2) or 1
            local keep_up = tall and (rail_top - (box.z - box.ez)) / (box.ez * 2) or 1
            if keep >= 0.7 and keep_up >= 0.3 and (keep < 1 or keep_up < 1) then
                local at = component:K2_GetComponentLocation()
                local scale = component:K2_GetComponentScale()
                local ok, problem = pcall(function()
                    component:SetMobility(2)
                    local along, up_axis = own_axes(component)
                    local factor = { 1, 1, 1 }
                    factor[along] = factor[along] * keep
                    factor[up_axis] = factor[up_axis] * keep_up
                    component:SetWorldScale3D(Vector3f.new(scale.x * factor[1], scale.y * factor[2], scale.z * factor[3]))
                    local centre = back + box.ey * keep
                    local up = (box.z - box.ez) + box.ez * keep_up
                    component:K2_SetWorldLocation(Vector3f.new(at.x, centre - (box.y - at.y) * keep,
                        up - (box.z - at.z) * keep_up), false, blank, true)
                end)
                say(string.format("cut %s: %.0f cm off the front, %.0f cm off the top%s", part, (1 - keep) * box.ey * 2,
                    (1 - keep_up) * box.ez * 2,
                    ok and "" or (", failed: " .. tostring(problem))))
            end
        end
    end
end

local function build(map)
    local parts = named_parts(map)
    if not parts.playfield_obj then
        find_by_shape(map, parts)
    end
    local playfield = parts.playfield_obj and world_box(parts.playfield_obj)
    if not playfield then
        local shell = parts.outline and world_box(parts.outline)
        if not shell then
            return false -- not loaded yet
        end
        playfield = { x = shell.x, y = shell.y, z = shell.z - shell.ez }
    end
    VRTM_stand = { playfield.x, playfield.y + 129.0, playfield.z + 58.0 }
    if diagnostics() then
        try(function() list_long_parts(map) end)
    end
    local head = parts.backbox and world_box(parts.backbox)
    say(string.format("playfield middle %.0f, %.0f, %.0f", playfield.x, playfield.y, playfield.z))

    local game_folder = full_name(parts.playfield_obj or parts.outline):match("/Game/Tables/([^/]+)/")
    tall_times = game_folder == "BETHESDA_Skyrim" and 2 or 1
    local shell = parts.outline and world_box(parts.outline)
    local walls = shell and { y = shell.y, ey = shell.ey }
    local first = parts.cabinet_sidewall_left and world_box(parts.cabinet_sidewall_left)
    local second = parts.cabinet_sidewall_right and world_box(parts.cabinet_sidewall_right)
    if walls and first and second then
        walls.wide, walls.x = math.abs(second.x - first.x), (first.x + second.x) / 2
    elseif walls and parts.sidewalls then
        local both = world_box(parts.sidewalls)
        if both then
            walls.wide, walls.x = both.ex * 2, both.x
        end
    end

    local function place(live)
        local ok, placed = pcall(intro_cabinet, game_folder, playfield, walls, live, try(function() return body_boxes(map) end))
        if not ok then
            say("intro cabinet failed: " .. tostring(placed))
        end
        if ok and placed then
            -- The intro cabinet has its own speaker panel where the table's floats, and its own rails: the
            -- table's plain ones would double them. The table's textured sides stay.
            for _, name in ipairs({ "backbox", "cabinet_frames" }) do
                try(function() parts[name]:SetVisibility(false, false) end)
            end
            try(function() hide_rails(map) end)
            if not native_placed then
                try(function() trim_front(map, playfield.y + (playfield.ey or 63) + 3, playfield.z) end)
            end
            shown_parts = parts
            show_sides()
            return
        end
        frame(parts, playfield, head)
    end

    local ok, manager = pcall(ask_manager, VRTM_table_id)
    if not ok then
        say("asking the manager failed: " .. tostring(manager))
    end
    -- Pinball M: the table stays as the game shows it, with no cabinet or DMD of ours.
    if ok and manager == false then
        say("no cabinet added in this game")
        return
    end
    if ok and manager then
        asking = { manager = manager, deadline = os.clock() + 8.0, place = place }
        return
    end
    place(nil)
end

-- What the game draws the score display with, to put it in the backbox's window: the parts of its dot matrix
-- widget, and any picture or material each of them holds ("VRTM display:").
local function describe(object)
    local text = full_name(object)
    local resource = try(function() return object.Brush.ResourceObject end)
    if resource then
        text = text .. " | picture " .. full_name(resource)
        local parent = try(function() return resource.Parent end)
        if parent then
            text = text .. " of " .. full_name(parent)
        end
    end
    return text
end

local function displays()
    local seen = 0
    for _, widget in ipairs(objects_of("Class /Script/UMG.UserWidget")) do
        local name = full_name(widget)
        -- The ones on screen, not the blueprints they were made from.
        local target = name:find("^WBP_RenderTarget_C /Engine/Transient") ~= nil
        if target then
            -- What the display window is drawn with: some tables only have a few-pixel strip here.
            local brush = try(function() return widget.ImageWidget.Brush end)
            local resource = brush and try(function() return brush.ResourceObject end)
            local size = brush and try(function() return brush.ImageSize end)
            log("VRTM display: render target " .. name .. " draws " .. (resource and full_name(resource) or "nothing") ..
                " size " .. (size and value_text(size) or "?"))
        end
        if seen < 6 and (target or name:find("^WBP_DotMatrix_C /Engine/Transient")) then
            seen = seen + 1
            log("VRTM display: " .. name)
            local class, lines = try(function() return widget:get_class() end), 0
            while class and lines < 60 do
                local of = try(function() return class:get_fname():to_string() end) or "?"
                if of == "UserWidget" then
                    break
                end
                local property = try(function() return class:get_child_properties() end)
                while property and lines < 60 do
                    lines = lines + 1
                    local field = property:get_fname():to_string()
                    local kind = try(function() return property:get_class():get_fname():to_string() end) or "?"
                    local value = try(function() return widget[field] end)
                    local shown = ""
                    if type(value) == "userdata" then
                        shown = try(function() return describe(value) end) or ""
                    elseif value ~= nil then
                        shown = tostring(value)
                    end
                    log("VRTM display:   " .. of .. "." .. field .. " : " .. kind .. " " .. shown)
                    property = try(function() return property:get_next() end)
                end
                class = try(function() return class:get_super_struct() end)
            end
        end
    end
    log("VRTM display: " .. seen .. " score displays looked at")
end

-- The score display, in the backbox's window. With cabinet mode on, the game draws it into an image of its
-- own for the display window (WBP_RenderTarget's ImageWidget). The display fills only the image's top left
-- quarter, so a surface twice the window's size is used. Y on a table moves and sizes it with the sticks.
function score_image()
    local best, best_shape, strips = nil, nil, 0
    for _, widget in ipairs(objects_of("Class /Script/UMG.UserWidget")) do
        local name = full_name(widget)
        if name:find("^WBP_RenderTarget_C /Engine/Transient") then
            local image = try(function() return widget.ImageWidget.Brush.ResourceObject end)
            if image then
                -- A render target has no Blueprint_GetSize: its own size, or the brush's.
                local brush = try(function() return widget.ImageWidget.Brush end)
                local drawn = brush and try(function() return brush.ImageSize end)
                local function axis(low, up) return drawn and (try(function() return drawn[low] end) or try(function() return drawn[up] end)) end
                local wide = try(function() return image:Blueprint_GetSizeX() end) or try(function() return image.SizeX end)
                    or axis("x", "X") or 4
                local tall = try(function() return image:Blueprint_GetSizeY() end) or try(function() return image.SizeY end)
                    or axis("y", "Y") or 1
                if diagnostics() then
                    log(string.format("VRTM dmd: image %s %sx%s", full_name(image):gsub("%%", ""), wide, tall))
                end
                local shape = wide / math.max(tall, 1)
                if wide < 64 then
                    strips = strips + 1
                end
                -- A strip a few pixels wide is not a display.
                if wide >= 64 and (not best or shape > best_shape) then
                    best, best_shape = image, shape
                end
            end
        end
    end
    return best, best_shape, strips
end

-- Diagnostics: every render target and every object whose class looks like a score display, with sizes and
-- properties, to find where the game keeps a sharper picture ("VRTM dmd survey:").
local function dmd_survey()
    for _, target in ipairs(objects_of("Class /Script/Engine.CanvasRenderTarget2D")) do
        local name = full_name(target)
        if name:find("Transient", 1, true) then
            log(string.format("VRTM dmd survey: render target %s %sx%s format %s", name,
                tostring(try(function() return target.SizeX end)), tostring(try(function() return target.SizeY end)),
                tostring(try(function() return target.RenderTargetFormat end))))
        end
    end
    for _, texture in ipairs(objects_of("Class /Script/Engine.Texture2D")) do
        local name = full_name(texture)
        if name:find("Transient", 1, true) or name:lower():find("dot", 1, true) or name:lower():find("dmd", 1, true) then
            log(string.format("VRTM dmd survey: texture %s %sx%s filter %s mips %s", name,
                tostring(try(function() return texture:Blueprint_GetSizeX() end)),
                tostring(try(function() return texture:Blueprint_GetSizeY() end)),
                tostring(try(function() return texture.Filter end)),
                tostring(try(function() return texture.MipGenSettings end))))
        end
    end
    local seen, looked = {}, 0
    for _, class_name in ipairs({ "Class /Script/CoreUObject.Object" }) do
        for _, object in ipairs(objects_of(class_name)) do
            local class = try(function() return object:get_class():get_fname():to_string() end) or ""
            local lower = class:lower()
            if (lower:find("dmd", 1, true) or lower:find("dotmatrix", 1, true) or lower:find("rendertarget", 1, true)
                or lower:find("canvaspainter", 1, true)) and not seen[class] and looked < 12 then
                seen[class] = true
                looked = looked + 1
                dump_properties(object, "survey " .. class)
            end
        end
    end
end

local function score_display(at)
    if diagnostics() then
        try(dmd_survey)
    end
    local image, shape = score_image()
    test_screen = nil
    if diagnostics() then
        for _, target in ipairs(objects_of("Class /Script/Engine.CanvasRenderTarget2D")) do
            if try(function() return target.SizeX end) == 1920 and try(function() return target.SizeY end) == 1080 then
                image, shape, test_screen = target, 16 / 9, true
                log("VRTM dmd: TEST showing the 1920x1080 render target " .. full_name(target))
            end
        end
    end
    full_image = image and full_name(image):find("CanvasRenderTarget", 1, true) and shape or nil
    if full_image and diagnostics() then
        log(string.format("VRTM dmd: the render target is %s x %s pixels", tostring(try(function() return image.SizeX end)),
            tostring(try(function() return image.SizeY end))))
    end
    local surface_mesh = load("StaticMesh", "/Engine/BasicShapes/Plane")
    if not (image and surface_mesh) then
        log("VRTM dmd: nothing to show it with")
        return
    end
    local plain = load("Material", "/Engine/EngineMaterials/Widget3DPassThrough_Translucent")
    if not plain then
        return
    end
    local world = uevr.api:get_engine().GameViewport.World
    local statics = find("Class /Script/Engine.GameplayStatics"):get_class_default_object()
    centre = at
    local location, scale = surface_place()
    local transform = StructObject.new(find("ScriptStruct /Script/CoreUObject.Transform"))
    transform.Translation = location
    -- Stood up to face the player, leaning back with the backbox.
    local roll = math.rad(SLOPE - 90) / 2
    transform.Rotation.X = math.sin(roll)
    transform.Rotation.W = math.cos(roll)
    transform.Scale3D = scale

    local actor = statics:BeginDeferredActorSpawnFromClass(world, find("Class /Script/Engine.StaticMeshActor"),
        transform, 1, nil)
    if not actor then
        log("VRTM dmd: couldn't make the surface")
        return
    end
    local component = actor.StaticMeshComponent
    component:SetMobility(2)
    log("VRTM dmd: shaping")
    component:SetStaticMesh(surface_mesh)
    log("VRTM dmd: painting")
    local material = component:CreateDynamicMaterialInstance(0, plain, "None")
    material:SetTextureParameterValue("SlateUI", image)
    local white = StructObject.new(find("ScriptStruct /Script/CoreUObject.LinearColor"))
    white.R, white.G, white.B, white.A = 1.0, 1.0, 1.0, 1.0
    material:SetVectorParameterValue("TintColorAndOpacity", white)
    try(function() material:SetScalarParameterValue("OpacityFromTexture", 1.0) end)
    try(function() component:SetCollisionEnabled(0) end)
    statics:FinishSpawningActor(actor, transform)
    surface = actor
    log("VRTM dmd: placed")
end

uevr.sdk.callbacks.on_pre_engine_tick(function()
    -- Both are set by vrtm_table.lua.
    local map = rawget(_G, "VRTM_table_id") and rawget(_G, "VRTM_level")
    -- The table script can lose the table for a moment (a menu opening, a read that fails): that isn't leaving it.
    if map then
        lost_at = nil
    elseif level then
        lost_at = lost_at or os.clock()
        if os.clock() - lost_at < 3.0 then
            return
        end
    end
    if map ~= level then
        level, since, done, asking = map, os.clock(), false, nil
        next_look = since + WAIT
        shown_parts, window, dmd_since = nil, nil, nil
        VRTM_stand, adjusting, surface = nil, false, nil
        return
    end
    if asking then
        local cabinet = dressed()
        if cabinet ~= nil then
            local place = asking.place
            asking = nil
            local placed, wrong = pcall(place, cabinet or nil)
            if not placed then
                say("failed: " .. tostring(wrong))
            end
        end
        return
    end
    if window and done and os.clock() >= (dmd_next or 0) then
        -- Some tables only have a small placeholder image at first: it is looked for again for a while.
        local image = score_image()
        dmd_since = dmd_since or os.clock()
        if not image and os.clock() - dmd_since < 20 then
            dmd_next = os.clock() + 1
        else
            local head = window
            window, dmd_since = nil, nil
            local ok, problem = pcall(score_display, head)
            if not ok then
                log("VRTM dmd: failed: " .. tostring(problem))
            end
        end
    end
    local now = os.clock()
    if not map or done or now < next_look then
        return
    end
    local ok, problem = pcall(build, map)
    if ok and problem == false and now - since < GIVE_UP then
        next_look = now + AGAIN
        return
    end
    done = true -- once, whatever happens
    if not ok then
        say("failed: " .. tostring(problem))
    elseif problem == false then
        say("no cabinet or playfield part in " .. map)
        try(function() list_long_parts(map) end)
    end
    if diagnostics() then
        ok, problem = pcall(displays)
        if not ok then
            log("VRTM display: failed: " .. tostring(problem))
        end
    end
end)

say("ready")
