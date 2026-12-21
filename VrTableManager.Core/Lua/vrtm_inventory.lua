-- VR Table Manager: what Pinball FX / Pinball M has loaded, for finding a table's missing cabinet.
-- Installed by the app before each VR launch when "list what's loaded" is ticked on Setup.
--
-- Nothing happens until you hold Back on a gamepad and press:
--   Start               write an inventory to UEVR's log ("VRTM inventory: ..." lines)
--   right stick click   show the next hidden part (the one before is hidden again)
--   left stick click    show every hidden part, or hide them all again
-- Showing a part only changes whether it is drawn, and is undone the same way.

-- Tells the other scripts to write their extra diagnostic lines to the log.
VRTM_diagnostics = true

local PER_TICK = 3000 -- objects looked at each frame, so the game doesn't stall
local LINES_PER_TICK = 100
local MOST_LINES = 6000

local BACK, START, L3, R3 = 0x0020, 0x0010, 0x0040, 0x0080

-- Hidden parts whose name suggests cabinet geometry are shown first.
local LIKELY = { "cab", "leg", "backbox", "playroom", "plastic", "apron", "rail", "side", "glass", "box" }

local function log(text)
    -- UEVR treats the text as a format string.
    text = tostring(text):sub(1, 900):gsub("[\r\n]+", " "):gsub("%%", "%%%%")
    uevr.params.functions.log_info(text)
end

local function try(get)
    local ok, value = pcall(get)
    if ok then
        return value
    end
    return nil
end

local queue, written = {}, 0

local function emit(text)
    if written < MOST_LINES then
        written = written + 1
        queue[#queue + 1] = "VRTM inventory: " .. text
        if written == MOST_LINES then
            queue[#queue + 1] = "VRTM inventory: line limit reached, the rest is left out"
        end
    end
end

local function full(object)
    return object and try(function()
        return object:get_full_name()
    end) or "none"
end

local function vector(v)
    if not v then
        return "?"
    end
    return try(function()
        return string.format("(%.0f, %.0f, %.0f)", v.x, v.y, v.z)
    end) or "?"
end

local function world_name()
    return try(function()
        return uevr.api:get_player_controller(0):get_outer():get_outer():get_fname():to_string()
    end) or "?"
end

local scan -- the scan under way, or nil
local hidden, hidden_world = {}, nil -- hidden mesh components from the last scan
local shown = {} -- components currently made visible, by position in `hidden`
local next_hidden = 0
local request -- a button press waiting for the next engine tick
local after_scan -- what to do once a scan asked for by a reveal has finished

local classes

local function find_classes()
    classes = {
        static = uevr.api:find_uobject("Class /Script/Engine.StaticMeshComponent"),
        skinned = uevr.api:find_uobject("Class /Script/Engine.SkinnedMeshComponent"),
    }
end

local function start_scan(write)
    if not classes then
        find_classes()
    end
    local objects = uevr.api:get_uobject_array()
    scan = {
        objects = objects,
        at = 0,
        count = objects:get_object_count(),
        write = write,
        class_info = {},
        components = 0,
        cabinet_objects = 0,
        world = world_name(),
    }
    hidden, hidden_world, shown, next_hidden = {}, scan.world, {}, 0
    queue, written = {}, 0
    if write then
        emit("start, level=" .. scan.world .. " table=" .. tostring(rawget(_G, "VRTM_table_id")) .. " "
            .. tostring(rawget(_G, "VRTM_table_name")) .. " objects=" .. scan.count)
        local camera = try(function()
            return uevr.api:get_player_controller(0).PlayerCameraManager:GetCameraLocation()
        end)
        emit("camera at " .. vector(camera))
    end
end

local function class_info(class)
    local key = class:get_address()
    local info = scan.class_info[key]
    if not info then
        local name = class:get_fname():to_string()
        info = {
            name = name,
            interesting = name:find("PlayRoom") ~= nil or name:find("Cabinet") ~= nil,
            is_mesh_asset = name == "StaticMesh" or name == "SkeletalMesh",
        }
        scan.class_info[key] = info
    end
    return info
end

local function mesh_component(object, index)
    local mesh = try(function()
        return object.StaticMesh
    end) or try(function()
        return object.SkeletalMesh
    end)
    local name = full(object)
    if not mesh or name:find("Default__", 1, true) then
        return
    end

    local owner = try(function()
        return object:get_outer()
    end)
    local visible = try(function()
        return object.bVisible
    end)
    local hidden_in_game = try(function()
        return object.bHiddenInGame
    end)
    local owner_hidden = owner and try(function()
        return owner.bHidden
    end)
    scan.components = scan.components + 1
    if visible == false or hidden_in_game == true or owner_hidden == true then
        hidden[#hidden + 1] = {
            object = object,
            owner = owner,
            index = index,
            address = object:get_address(),
            name = name,
            visible = visible,
            hidden_in_game = hidden_in_game,
            owner_hidden = owner_hidden,
        }
    end

    if scan.write then
        local bounds = try(function()
            return mesh:GetBounds()
        end)
        emit(string.format("component %s | owner=%s | mesh=%s | visible=%s hiddenInGame=%s actorHidden=%s",
            name, full(owner), full(mesh), tostring(visible), tostring(hidden_in_game), tostring(owner_hidden)))
        emit(string.format("  at %s scale %s mesh box %s centre %s",
            vector(try(function()
                return object:K2_GetComponentLocation()
            end)),
            try(function()
                local s = object:K2_GetComponentScale()
                return string.format("(%.2f, %.2f, %.2f)", s.x, s.y, s.z)
            end) or "?",
            vector(try(function()
                return bounds.BoxExtent
            end)),
            vector(try(function()
                return bounds.Origin
            end))))
    end
end

local function cabinet_object(object, class_name)
    scan.cabinet_objects = scan.cabinet_objects + 1
    if not scan.write then
        return
    end
    emit("object " .. class_name .. " | " .. full(object))
    for _, property in ipairs({ "DefaultCabinet", "CustomCabinet", "DefaultCabinetChildActor", "CabinetActorData" }) do
        local value = try(function()
            return object[property]
        end)
        if value ~= nil then
            emit("  " .. property .. " = " .. full(value))
        end
    end
end

local function look_at(object, index)
    local class = object:get_class()
    if not class then
        return
    end
    local info = class_info(class)
    if (classes.static and object:is_a(classes.static)) or (classes.skinned and object:is_a(classes.skinned)) then
        mesh_component(object, index)
    elseif info.interesting then
        cabinet_object(object, info.name)
    elseif info.is_mesh_asset and scan.write then
        local name = full(object)
        local lower = name:lower()
        if lower:find("cab") or lower:find("playroom") then
            scan.cabinet_objects = scan.cabinet_objects + 1
            emit("mesh asset " .. name)
        end
    end
end

local function finish_scan()
    table.sort(hidden, function(a, b)
        local function rank(entry)
            local lower = entry.name:lower()
            for position, word in ipairs(LIKELY) do
                if lower:find(word, 1, true) then
                    return position
                end
            end
            return #LIKELY + 1
        end
        local left, right = rank(a), rank(b)
        if left ~= right then
            return left < right
        end
        return a.name < b.name
    end)
    if scan.write then
        emit(string.format("done, %d mesh components (%d hidden), %d cabinet or playroom objects",
            scan.components, #hidden, scan.cabinet_objects))
    else
        log("VRTM reveal: " .. #hidden .. " hidden parts found")
    end
    scan = nil
end

local function scan_some()
    local last = math.min(scan.at + PER_TICK, scan.count)
    for index = scan.at, last - 1 do
        local ok, problem = pcall(function()
            local object = scan.objects:get_object(index)
            if object then
                look_at(object, index)
            end
        end)
        if not ok and not scan.failed then
            scan.failed = true
            emit("skipped an object: " .. tostring(problem))
        end
    end
    scan.at = last
    if last >= scan.count then
        finish_scan()
    end
end

-- A part kept from a scan may have been destroyed since: only touch it while it's still in its place.
local function alive(entry)
    return try(function()
        local now = uevr.api:get_uobject_array():get_object(entry.index)
        return now ~= nil and now:get_address() == entry.address
    end) == true
end

local function set_shown(position, on)
    local entry = hidden[position]
    if not alive(entry) then
        shown[position] = nil
        return false
    end

    local ok, problem = pcall(function()
        if on then
            if entry.owner_hidden == true then
                entry.owner:SetActorHiddenInGame(false)
            end
            entry.object:SetHiddenInGame(false, false)
            entry.object:SetVisibility(true, false)
        else
            entry.object:SetVisibility(entry.visible ~= false, false)
            entry.object:SetHiddenInGame(entry.hidden_in_game == true, false)
            if entry.owner_hidden == true then
                entry.owner:SetActorHiddenInGame(true)
            end
        end
    end)
    if not ok then
        log("VRTM reveal: couldn't change " .. entry.name .. ": " .. tostring(problem))
        return false
    end
    shown[position] = on or nil
    return true
end

local function hide_all()
    for position in pairs(shown) do
        set_shown(position, false)
    end
end

local function reveal(what)
    if hidden_world ~= world_name() then
        -- Another map since the scan: what was found there is gone.
        hidden, shown, next_hidden = {}, {}, 0
        after_scan = what
        start_scan(false)
        return
    end
    if #hidden == 0 then
        log("VRTM reveal: nothing is hidden here")
        return
    end

    if what == "next" then
        hide_all()
        next_hidden = next_hidden % #hidden + 1
        local ok = set_shown(next_hidden, true)
        log(string.format("VRTM reveal: %d/%d %s %s", next_hidden, #hidden, ok and "showing" or "gone:", hidden[next_hidden].name))
    elseif next(shown) then
        hide_all()
        next_hidden = 0
        log("VRTM reveal: all hidden again")
    else
        local done = 0
        for position = 1, #hidden do
            if set_shown(position, true) then
                done = done + 1
            end
        end
        log("VRTM reveal: showing all " .. done .. " hidden parts")
    end
end

local function tick()
    if scan then
        scan_some()
        if not scan and after_scan then
            local what = after_scan
            after_scan = nil
            reveal(what)
        end
    elseif request then
        local what = request
        request = nil
        if what == "inventory" then
            hide_all() -- so parts shown by hand aren't listed as visible
            start_scan(true)
        else
            reveal(what)
        end
    end

    for _ = 1, LINES_PER_TICK do
        local line = table.remove(queue, 1)
        if not line then
            break
        end
        log(line)
    end
end

-- With table detection on, each new map is also listed by itself once it has been there a while: not every
-- controller has a Back and a Start a script can see.
local AUTO_WAIT, AUTO_MOST = 10.0, 4
local listed, maps, map, map_since = {}, 0, nil, 0

local function list_by_itself()
    local level = rawget(_G, "VRTM_level")
    if not level or level:find("Startup") or level:find("Transition") or listed[level] or maps >= AUTO_MOST then
        return
    end
    if level ~= map then
        map, map_since = level, os.clock()
    elseif os.clock() - map_since >= AUTO_WAIT and not scan and not request then
        request, listed[level], maps = "inventory", true, maps + 1
        log("VRTM inventory: listing " .. level .. " by itself")
    end
end

uevr.sdk.callbacks.on_pre_engine_tick(function()
    pcall(list_by_itself)
    local ok, problem = pcall(tick)
    if not ok then
        scan, request, after_scan = nil, nil, nil
        log("VRTM inventory: stopped: " .. tostring(problem))
    end
end)

local held = 0
uevr.sdk.callbacks.on_xinput_get_state(function(retval, user_index, state)
    if user_index ~= 0 then
        return
    end

    local buttons = state.Gamepad.wButtons
    local now_held = 0
    if (buttons & BACK) ~= 0 then
        now_held = buttons & (START | L3 | R3)
        -- The game mustn't act on these.
        state.Gamepad.wButtons = buttons & ~(START | L3 | R3)
    end

    -- Only asked for here: the game's objects are touched from the engine tick.
    local pressed = now_held & ~held
    held = now_held
    if (pressed & START) ~= 0 then
        request = "inventory"
    elseif (pressed & R3) ~= 0 then
        request = "next"
    elseif (pressed & L3) ~= 0 then
        request = "all"
    end
end)

log("VRTM inventory: ready, hold Back and press Start")
