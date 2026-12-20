-- VR Table Manager: an experiment. Can a script put new geometry into a Pinball FX table?
-- Installed with the diagnostics. A few seconds into a table it places one flat block, about 50 cm
-- wide and 30 cm tall, just above the part the table calls "backbox", and logs each step on lines
-- starting "VRTM block:". Nothing in the game's files is changed; the block goes when the table does.

local WAIT = 4.0 -- seconds on a table first
local WIDE, DEEP, TALL = 50.0, 2.0, 30.0 -- cm

local placed, level, since = {}, nil, 0

local function log(text)
    uevr.params.functions.log_info(("VRTM block: " .. tostring(text)):gsub("%%", "%%%%"))
end

local function find(name)
    return uevr.api:find_uobject(name)
end

local function full_name(object)
    local ok, name = pcall(function()
        return object:get_full_name()
    end)
    return ok and name or ""
end

-- The table's backbox, or failing that its cabinet: where it is and how far up it reaches.
local function anchor(map)
    local class = find("Class /Script/Engine.StaticMeshComponent")
    for _, wanted in ipairs({ ".PersistentLevel.backbox.", ".PersistentLevel.cabinet." }) do
        for _, component in ipairs(class:get_objects_matching(false) or {}) do
            local name = full_name(component)
            if name:find(map, 1, true) and name:find(wanted, 1, true) then
                local at = component:K2_GetComponentLocation()
                local ok, top = pcall(function()
                    local box = component.StaticMesh.ExtendedBounds
                    return box.Origin.z + box.BoxExtent.z
                end)
                return at.x, at.y, at.z + (ok and top or 40.0), wanted
            end
        end
    end
    return nil
end

-- Any plain shape the game has loaded; the cube is the one wanted.
local function shape()
    for _, name in ipairs({ "Cube", "Sphere" }) do
        local mesh = find("StaticMesh /Engine/BasicShapes/" .. name .. "." .. name)
        if mesh then
            return mesh, name
        end
    end
    return nil
end

local function place(map)
    local mesh, kind = shape()
    if not mesh then
        log("no basic shape is loaded")
        return
    end
    local x, y, top, part = anchor(map)
    if not x then
        log("no backbox or cabinet in " .. map)
        return
    end
    log(string.format("placing a %s above %s at %.0f, %.0f, %.0f", kind, part, x, y, top))

    local world = uevr.api:get_engine().GameViewport.World
    local statics = find("Class /Script/Engine.GameplayStatics"):get_class_default_object()
    local transform = StructObject.new(find("ScriptStruct /Script/CoreUObject.Transform"))
    transform.Translation = Vector3f.new(x, y, top + TALL / 2 + 2.0)
    transform.Rotation.W = 1.0
    transform.Scale3D = Vector3f.new(WIDE / 100.0, DEEP / 100.0, TALL / 100.0)

    local actor = statics:BeginDeferredActorSpawnFromClass(world, find("Class /Script/Engine.StaticMeshActor"),
        transform, 1, nil)
    if not actor then
        log("the game didn't create an actor")
        return
    end
    log("actor created")
    local component = actor.StaticMeshComponent
    component:SetMobility(2) -- movable, or the mesh can't be set
    component:SetStaticMesh(mesh)
    statics:FinishSpawningActor(actor, transform)
    log("placed " .. full_name(actor))
end

uevr.sdk.callbacks.on_pre_engine_tick(function()
    -- Both are set by vrtm_table.lua.
    local map = rawget(_G, "VRTM_table_id") and rawget(_G, "VRTM_level")
    if map ~= level then
        level, since = map, os.clock()
        return
    end
    if not map or placed[map] or os.clock() - since < WAIT then
        return
    end
    placed[map] = true -- once, whatever happens
    local ok, problem = pcall(place, map)
    if not ok then
        log("failed: " .. tostring(problem))
    end
end)

log("ready")
