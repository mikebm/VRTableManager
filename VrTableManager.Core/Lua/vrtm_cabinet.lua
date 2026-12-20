-- VR Table Manager: builds what a Pinball FX table lacks in a headset: the body under the playfield, legs, and a
-- backbox above the speaker panel. Installed with the diagnostics while it is being tried out.
--
-- The table's own parts give the size and the look: "cabinet" (the walls round the playfield), "backbox" (the
-- speaker panel) and "cabinet_sidewall_left", whose mesh is copied for each new wall. Only new objects are made,
-- in the running game; they go when the table does. Each step is logged on lines starting "VRTM cabinet:".
-- It also logs what the game draws the DMD and backglass with ("VRTM display:"), to put them on the backbox later.

local WAIT = 4.0 -- seconds on a table first
local BODY = 28.0 -- cm of cabinet under the playfield
local LEG = 62.0 -- cm from the body to the floor
local BOX_TALL, BOX_DEEP = 62.0, 14.0 -- the backbox above the speaker panel

local built, level, since = {}, nil, 0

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

local function basic(name)
    return find("StaticMesh /Engine/BasicShapes/" .. name .. "." .. name)
end

local function spawn(mesh, material, x, y, z, sx, sy, sz, yaw)
    local world = uevr.api:get_engine().GameViewport.World
    local statics = find("Class /Script/Engine.GameplayStatics"):get_class_default_object()
    local transform = StructObject.new(find("ScriptStruct /Script/CoreUObject.Transform"))
    transform.Translation = Vector3f.new(x, y, z)
    transform.Rotation.Z = math.sin(math.rad(yaw) / 2)
    transform.Rotation.W = math.cos(math.rad(yaw) / 2)
    transform.Scale3D = Vector3f.new(sx, sy, sz)

    local actor = statics:BeginDeferredActorSpawnFromClass(world, find("Class /Script/Engine.StaticMeshActor"),
        transform, 1, nil)
    if not actor then
        return false
    end
    local component = actor.StaticMeshComponent
    component:SetMobility(2) -- movable, or the mesh can't be set
    component:SetStaticMesh(mesh)
    if material then
        component:SetMaterial(0, material)
    end
    -- Nothing new may get in the ball's way.
    try(function()
        component:SetCollisionEnabled(0)
    end)
    statics:FinishSpawningActor(actor, transform)
    return true
end

-- What each new piece is made of: a cube when the game has one loaded, else the table's own wall.
local function kit(parts)
    local wall = parts.cabinet_sidewall_left or parts.cabinet_sidewall_right
    local cube = basic("Cube")
    local origin, extent
    if wall then
        origin, extent = mesh_bounds(wall.StaticMesh)
    end
    return {
        cube = cube,
        wall = wall and wall.StaticMesh,
        wide = extent and extent.y * 2,
        tall = extent and extent.z * 2,
        skin = material_of(wall) or material_of(parts.cabinet),
        metal = material_of(parts.cabinet_frames) or material_of(wall),
        round = basic("Cylinder"),
    }
end

local made, wanted = 0, 0

-- A wall `long` cm long and `tall` cm high, its middle at x, y, z; yaw 0 runs along the table.
local function panel(with, x, y, z, long, tall, yaw, thick)
    wanted = wanted + 1
    local ok
    if with.cube then
        ok = spawn(with.cube, with.skin, x, y, z, (thick or 2.0) / 100, long / 100, tall / 100, yaw)
    elseif with.wall and with.wide > 0 and with.tall > 0 then
        -- The table's wall has one face: two of them, back to back.
        ok = spawn(with.wall, nil, x, y, z, 1, long / with.wide, tall / with.tall, yaw)
        ok = spawn(with.wall, nil, x, y, z, 1, long / with.wide, tall / with.tall, yaw + 180) and ok
    end
    if ok then
        made = made + 1
    end
end

local function leg(with, x, y, top)
    local z = top - LEG / 2
    if with.round then
        wanted = wanted + 1
        if spawn(with.round, with.metal, x, y, z, 0.05, 0.05, LEG / 100, 0) then
            made = made + 1
        end
    else
        panel(with, x, y, z, 5.0, LEG, 0, 5.0)
        panel(with, x, y, z, 5.0, LEG, 90, 5.0)
    end
end

local function build(map)
    local parts = parts_of(map, { "cabinet", "cabinet_sidewall_left", "cabinet_sidewall_right", "cabinet_frames",
        "backbox", "playfield_obj" })
    local shell = parts.cabinet and world_box(parts.cabinet) or parts.playfield_obj and world_box(parts.playfield_obj)
    if not shell then
        say("no cabinet or playfield part in " .. map)
        return
    end
    local with = kit(parts)
    if not with.cube and not with.wall then
        say("nothing to make walls from in " .. map)
        return
    end

    local left, right = shell.x - shell.ex, shell.x + shell.ex
    local far, near = shell.y - shell.ey, shell.y + shell.ey
    local floor = shell.z - shell.ez
    local head = parts.backbox and world_box(parts.backbox)
    say(string.format("table x %.0f..%.0f, y %.0f..%.0f, floor %.0f; speaker panel %s; walls from %s", left, right,
        far, near, floor, head and string.format("y %.0f, z %.0f..%.0f", head.y, head.z - head.ez, head.z + head.ez)
        or "missing", with.cube and "cubes" or "the table's side wall"))

    say("skin " .. full_name(with.skin) .. ", metal " .. full_name(with.metal))
    made, wanted = 0, 0
    local under = floor - BODY / 2
    panel(with, left, shell.y, under, near - far, BODY, 0)
    panel(with, right, shell.y, under, near - far, BODY, 0)
    panel(with, shell.x, near, under, right - left, BODY, 90)
    panel(with, shell.x, far, under, right - left, BODY, 90)
    for _, x in ipairs({ left + 4, right - 4 }) do
        for _, y in ipairs({ far + 5, near - 5 }) do
            leg(with, x, y, floor - BODY)
        end
    end

    local base = head and head.z + head.ez or floor + shell.ez * 2
    local y = head and head.y or far
    local half = (right - left) / 2 + 4
    local middle = base + BOX_TALL / 2
    panel(with, shell.x, y - BOX_DEEP / 2, middle, half * 2, BOX_TALL, 90)
    panel(with, shell.x - half, y, middle, BOX_DEEP, BOX_TALL, 0)
    panel(with, shell.x + half, y, middle, BOX_DEEP, BOX_TALL, 0)
    panel(with, shell.x, y, base + BOX_TALL - 2, half * 2, 4.0, 90, BOX_DEEP)
    say(string.format("built %d of %d parts", made, wanted))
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
        level, since = map, os.clock()
        return
    end
    if not map or built[map] or os.clock() - since < WAIT then
        return
    end
    built[map] = true -- once, whatever happens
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
