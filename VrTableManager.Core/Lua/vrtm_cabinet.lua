-- VR Table Manager: gives a Pinball FX table a cabinet in a headset. Installed with the diagnostics while it is
-- being tried out.
--
-- First choice is the game's own intro room cabinet, with the table's artwork: its mesh and materials are loaded
-- through the game's asset loader and put on new objects round the table. If that fails, a frame is built to the
-- same measurements. Only new objects are made, in the running game; they go when the table does. Each step is
-- logged on lines starting "VRTM cabinet:". It also logs what the game draws the DMD and backglass with
-- ("VRTM display:"), to put them on the backbox later.

local WAIT = 4.0 -- seconds on a table first

-- The intro room cabinet, in cm from the floor under its middle: its playfield slopes down towards the player,
-- and this point of it (near the middle) is what goes on the table's flat playfield.
local SLOPE = 6.5 -- degrees
local INSIDE_Y, INSIDE_Z = 3.0, 83.0
local INSIDE_WIDE, INSIDE_LONG = 66.0, 126.0 -- the room between its walls
local WIDE, LONG, TOP = 76.0, 150.0, 192.0

local BODY = 34.0 -- cm of frame body under the playfield
local BOX_DEEP = 16.0

local done, level, since = false, nil, 0

local function log(text)
    uevr.params.functions.log_info((tostring(text)):gsub("%%", "%%%%"))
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

-- Loads a game asset by path ("/Game/Folder/Asset", and the object's name when it isn't the asset's).
local function load(kind, path, object)
    local name = object or path:match("[^/]+$")
    local whole = path .. "." .. name
    local found = find(kind .. " " .. whole)
    if found then
        return found
    end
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

local function spawn(mesh, materials, at, scale, yaw, roll)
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
        if full_name(material):find("Glass", 1, true) then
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
    return true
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

-- The intro room's cabinet round the table: the table's own if its blueprint loads, else the plain one.
local function intro_cabinet(game_folder, playfield, walls)
    local mesh, materials, from
    if game_folder then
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
    if not mesh then
        mesh = load("StaticMesh", "/Game/PlayRoom/Meshes/S_MyTablesPinballCab")
        from = "the plain intro cabinet"
    end
    if not mesh then
        return false
    end
    -- Stretched to take the table's own walls, which are a little wider and longer than the intro cabinet's.
    local wide, long = 1.0, 1.0
    local middle = playfield
    if walls then
        wide = math.max(1.0, (walls.ex * 2 + 6) / INSIDE_WIDE)
        long = math.max(1.0, (walls.ey * 2 + 3) / INSIDE_LONG)
        middle = { x = walls.x, y = walls.y }
    end
    local turn = math.rad(SLOPE)
    local at = {
        middle.x,
        middle.y - (INSIDE_Y * long * math.cos(turn) - INSIDE_Z * math.sin(turn)),
        playfield.z - INSIDE_Z * math.cos(turn) - 1.0,
    }
    if not spawn(mesh, materials, at, { wide, long, 1 }, 0, -SLOPE) then
        return false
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

-- How the intro room puts a table's artwork on its cabinet isn't known yet: record what the table's cabinet
-- data holds, and what the cabinet classes can be told to do ("VRTM art:").
local function members(class, label, object)
    local seen = 0
    while class and seen < 80 do
        local name = try(function() return class:get_fname():to_string() end) or "?"
        if name == "Actor" or name == "Object" or name == "DataAsset" or name == "PrimaryDataAsset" then
            return
        end
        local property = try(function() return class:get_child_properties() end)
        while property and seen < 80 do
            seen = seen + 1
            local field = property:get_fname():to_string()
            local kind = try(function() return property:get_class():get_fname():to_string() end) or "?"
            local value = object and try(function() return object[field] end)
            local shown = value ~= nil and (full_name(value) ~= "" and full_name(value) or tostring(value)) or ""
            log("VRTM art: " .. label .. " " .. name .. "." .. field .. " : " .. kind .. " " .. shown)
            property = try(function() return property:get_next() end)
        end
        local child = try(function() return class:get_children() end)
        while child and seen < 80 do
            seen = seen + 1
            log("VRTM art: " .. label .. " function " .. name .. "." .. tostring(try(function()
                return child:get_fname():to_string()
            end)))
            child = try(function() return child:get_next() end)
        end
        class = try(function() return class:get_super_struct() end)
    end
end

local function art(game_folder)
    local data = load("PFXPlayRoomCabinetActorData",
        "/Game/Tables/" .. game_folder .. "/Cabinet/CabinetData_" .. game_folder)
    if data then
        members(data:get_class(), "data", data)
    end
    for _, name in ipairs({ "PFXPlayRoomCabinetActor", "PFXPlayRoomCabinetManager" }) do
        members(find("Class /Script/PinballFX." .. name), "class")
    end
end

local function build(map)
    local parts = parts_of(map, { "cabinet", "cabinet_sidewall_left", "cabinet_sidewall_right", "cabinet_frames",
        "backbox", "playfield_obj" })
    local playfield = parts.playfield_obj and world_box(parts.playfield_obj)
    if not playfield then
        local shell = parts.cabinet and world_box(parts.cabinet)
        if not shell then
            say("no cabinet or playfield part in " .. map)
            return
        end
        playfield = { x = shell.x, y = shell.y, z = shell.z - shell.ez }
    end
    local head = parts.backbox and world_box(parts.backbox)
    say(string.format("playfield middle %.0f, %.0f, %.0f", playfield.x, playfield.y, playfield.z))

    local game_folder = full_name(parts.playfield_obj or parts.cabinet):match("/Game/Tables/([^/]+)/")
    if game_folder then
        local done_art, wrong = pcall(art, game_folder)
        if not done_art then
            log("VRTM art: failed: " .. tostring(wrong))
        end
    end
    local ok, placed = pcall(intro_cabinet, game_folder, playfield,
        parts.cabinet and world_box(parts.cabinet))
    if not ok then
        say("intro cabinet failed: " .. tostring(placed))
    end
    if ok and placed then
        -- The intro cabinet has its own speaker panel where the table's floats, and its own rails: the table's
        -- plain ones would double them. The table's textured sides stay.
        for _, name in ipairs({ "backbox", "cabinet_frames" }) do
            try(function() parts[name]:SetVisibility(false, false) end)
        end
        return
    end
    frame(parts, playfield, head)
end

-- The widgets and render targets the game could be drawing its displays with.
local function displays()
    local count = 0
    for _, class_name in ipairs({ "Class /Script/UMG.UserWidget", "Class /Script/Engine.TextureRenderTarget2D" }) do
        for _, object in ipairs(objects_of(class_name)) do
            local name = full_name(object)
            local low = name:lower()
            if count < 60 and (low:find("dotmatrix") or low:find("dmd") or low:find("backglass")
                    or low:find("cabinet") or low:find("rendertarget")) then
                count = count + 1
                log("VRTM display: " .. name)
            end
        end
    end
    log("VRTM display: " .. count .. " listed")
end

uevr.sdk.callbacks.on_pre_engine_tick(function()
    -- Both are set by vrtm_table.lua.
    local map = rawget(_G, "VRTM_table_id") and rawget(_G, "VRTM_level")
    if map ~= level then
        level, since, done = map, os.clock(), false
        return
    end
    if not map or done or os.clock() - since < WAIT then
        return
    end
    done = true -- once, whatever happens
    local ok, problem = pcall(build, map)
    if not ok then
        say("failed: " .. tostring(problem))
    end
    ok, problem = pcall(displays)
    if not ok then
        log("VRTM display: failed: " .. tostring(problem))
    end
end)

say("ready")
