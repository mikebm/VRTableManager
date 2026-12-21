-- VR Table Manager: steady camera for Pinball FX / Pinball M.
-- Installed by the app before each VR launch; a changed copy is kept as vrtm_camera.lua.bak.
--
-- The game flies its camera about (zooming onto a table, moving round the menu room), which in a
-- headset moves the whole room and the menus with it, and each menu tab's camera tilts its own way.
-- This holds the view still, keeps it level, and lets you place yourself. Hold Back on a gamepad:
--   Y                 change how the camera behaves: cuts, locked
--   D-pad up / down   raise / lower yourself
--   D-pad left/right  turn
--   LB / RB           move back / forward
--   LT / RT           move left / right
--   X                 recenter on where your head is facing
--   B                 undo your height, turn and move
--
-- With Quest controllers turned on in Setup, hold the left Menu button, or hold the left stick clicked
-- in for half a second, and use:
--   right stick up / down      raise / lower yourself
--   right stick left / right   turn
--   left / right grip          move back / forward
--   left / right trigger       move left / right
--   A                          recenter
--   B                          change how the camera behaves
--   click the right stick      undo your height, turn and move
--
-- With the keyboard turned on in Setup (Num Lock on): keypad 8 / 2 raise and lower, 4 / 6 move left and right,
-- 7 / 1 move forward and back, 9 / 3 tilt up and down, 5 recenters, 0 undoes, . changes the mode.
--
--   cuts    hold the view while the game's camera is moving, then jump to where it stops. A slow
--           drift isn't followed. One view is then kept for as long as you stay on a table; Back + X
--           takes the game's current view again. On a table that view is the first one the camera
--           rests on, unless the cabinet script has set a standing place. A menu map with a spot
--           (MENU_SPOTS) is always seen from it, and nothing moves it but recentering.
--   locked  hold the view as it is now
--   off     the game's own camera
-- This runs before UEVR adds your head movement, so looking around always works.
--
-- With the table script (vrtm_table.lua), each table keeps its own position: what
-- you change while a table is loaded is that table's. The main menu's view is fixed: only recentering works there.

local MODES = { "cuts", "locked", "off" }

local MOVE_SPEED = 25.0 -- game units (about cm) per second that count as the camera moving
local TURN_SPEED = 10.0 -- degrees per second that count as turning
local SETTLE = 0.35 -- seconds still before jumping to the new view
local SAMPLE = 0.05 -- seconds between speed measurements
local FAR_MOVE, FAR_TURN = 200.0, 30.0 -- this different from the held view is a new place, however slowly reached
local MENU_HOLD = 3.0 -- seconds in the menus before their view is kept
local TABLE_STILL = 1.5 -- seconds a table's camera must sit still before its view is taken, once
local STEP_MOVE = 10.0 -- game units per press
local STEP_TURN = 15.0 -- degrees per press

local UP, DOWN, LEFT, RIGHT = 0x0001, 0x0002, 0x0004, 0x0008
local BACK, LB, RB, B, X, Y = 0x0020, 0x0100, 0x0200, 0x2000, 0x4000, 0x8000
local LT, RT = 0x10000, 0x20000 -- the triggers, which XInput doesn't give as buttons
local TRIGGER = 100 -- out of 255: a trigger pulled
local TILT_UP, TILT_DOWN = 0x40000, 0x80000 -- the keyboard only
local STEP_TILT = 5.0 -- degrees per press

-- UEVR 1.05 gives scripts no json or file access. The app writes your saved placement into the
-- lines below before each launch, and reads changes back from the log lines this script writes.
local START_MODE, START_HEIGHT, START_TURN, START_FORWARD, START_SIDE = "cuts", 0, 0, 0, 0
local KEYBOARD = false
-- Saved positions by table id, as { mode, height, turn, forward, side }.
local TABLE_PLACES = {}
-- The menu spot of each of the game's maps, as { x, y, z, yaw }: the view every menu there is seen from.
local MENU_SPOTS = {}

local mode = 1
for index, name in ipairs(MODES) do
    if name == START_MODE then
        mode = index
    end
end
local height, turn, forward, side = START_HEIGHT, START_TURN, START_FORWARD, START_SIDE
local tilt = 0.0 -- looking up (+) or down (-); kept for each table until the game closes
local tilts = {}

local shown, sample, sample_at, moved_at
local changed = false -- the game's camera has made a move since the held view was taken
-- With table detection: the menus or table being looked at, since when, and whether its view is kept.
local scene, scene_since, kept
local loaded_at -- when the game last said a table is loaded

-- Positions by table id, with 0 for no table.
local places = { [0] = { mode, height, turn, forward, side } }
for id, place in pairs(TABLE_PLACES) do
    for index, name in ipairs(MODES) do
        -- "off" saved for one table (an older build let Y choose it) would leave that table to the game's camera.
        if name == place[1] and name ~= "off" then
            places[id] = { index, place[2], place[3], place[4], place[5] or 0 }
        end
    end
end
local current -- the table whose position is in use, or nil

-- vrtm_table.lua sets VRTM_table_id while a table is loaded.
local function follow_table()
    local id = rawget(_G, "VRTM_table_id")
    if id == current then
        return
    end
    current = id
    local place = places[id or 0] or places[0]
    if place[1] ~= mode then
        shown = nil
    end
    mode, height, turn, forward, side = place[1], place[2], place[3], place[4], place[5]
    tilt = tilts[id or 0] or 0.0
end

local function log(text)
    uevr.params.functions.log_info("VRTM camera: " .. text)
end

local function turned(a, b)
    return math.abs((a - b + 180) % 360 - 180)
end

local function is_moving(now_at, before, seconds)
    local dx, dy, dz = now_at[1] - before[1], now_at[2] - before[2], now_at[3] - before[3]
    local angle = math.max(turned(now_at[4], before[4]), turned(now_at[5], before[5]))
    return math.sqrt(dx * dx + dy * dy + dz * dz) / seconds > MOVE_SPEED or angle / seconds > TURN_SPEED
end

local function is_far(now_at, held)
    local dx, dy, dz = now_at[1] - held[1], now_at[2] - held[2], now_at[3] - held[3]
    local angle = math.max(turned(now_at[4], held[4]), turned(now_at[5], held[5]))
    return math.sqrt(dx * dx + dy * dy + dz * dz) > FAR_MOVE or angle > FAR_TURN
end

-- Where the game is, from vrtm_table.lua: a table id, or text for the menus. nil when it isn't installed or can't
-- tell. Each of the game's maps is a place of its own, so a view from one is never kept into the next.
local function scene_now()
    -- A map that isn't the menu room is a table's, from the moment it opens: the game reports the table a little
    -- later, and until then its camera is flying in, which is no menu to follow.
    local map = rawget(_G, "VRTM_level")
    if map and not (map:find("PlayRoom") or map:find("Startup") or map:find("Transition")) then
        return "table " .. map
    end
    if rawget(_G, "VRTM_in_menu") == true then
        return "menus " .. tostring(rawget(_G, "VRTM_level") or "")
    end
    return rawget(_G, "VRTM_table_id")
end

-- The startup and loading screens: their camera is nowhere to stay.
local function passing(here)
    return type(here) == "string" and (here:find("Startup") or here:find("Transition")) ~= nil
end

-- Keeps the view being shown as the spot of the map it belongs to.
local function keep_spot(map)
    if map then
        MENU_SPOTS[map] = { shown[1], shown[2], shown[3], shown[5] }
        log(string.format("spot %s %.0f %.0f %.0f %.0f", map, shown[1], shown[2], shown[3], shown[5]))
    end
end

-- Which view to show, from the game's, in cuts mode.
local function cut_to(game, now)
    local here = scene_now()
    if here ~= scene then
        scene, scene_since, kept = here, now, false
        if here then
            shown, changed = game, false -- the old place's view means nothing here
        end
    end
    local on_table = type(here) == "number" or (type(here) == "string" and here:find("^table ") ~= nil)
    local loaded = rawget(_G, "VRTM_table_id") ~= nil
    loaded_at = loaded and (loaded_at or now) or nil

    -- The game flies its camera between chairs and corners in the menus, and about a table as it starts: with a
    -- spot for this map, none of that matters.
    -- On a table whose playfield is found, everyone stands in the same place (vrtm_cabinet.lua measures it).
    local stand = on_table and rawget(_G, "VRTM_stand")
    if stand then
        shown, changed, kept = { stand[1], stand[2], stand[3], 0, -90 }, false, true
        return
    end
    local level = here and not passing(here) and rawget(_G, "VRTM_level")
    local spot = level and MENU_SPOTS[level]
    if spot then
        shown, changed, kept = { spot[1], spot[2], spot[3], 0, spot[4] }, false, true
        return
    end
    if kept then
        return
    end

    if on_table then
        -- One cut, to where the camera comes to rest once the table is loaded: none of its opening moves.
        if loaded and now - math.max(moved_at, loaded_at) >= TABLE_STILL then
            shown, changed, kept = game, false, true
            keep_spot(level)
        end
        return
    end

    local settled = now - moved_at >= SETTLE
    if settled and (changed or is_far(game, shown)) then
        shown, changed = game, false
    end
    -- Only a settled view is kept: a camera still moving (leaving a table, say) is never taken mid-move.
    if here and not passing(here) and now - scene_since >= MENU_HOLD and settled then
        kept = true
        keep_spot(level)
    end
end

-- The menus of a map with a spot are seen from there, and nothing you press moves it.
local function menu_spot()
    local level = rawget(_G, "VRTM_in_menu") == true and rawget(_G, "VRTM_level")
    return level and MENU_SPOTS[level]
end

uevr.sdk.callbacks.on_early_calculate_stereo_view_offset(
    function(device, view_index, world_to_meters, position, rotation, is_double)
        follow_table()
        if MODES[mode] == "off" then
            return
        end

        local spot = menu_spot()
        if spot then
            shown, scene = nil, nil -- start afresh on whatever comes next
            position.x, position.y, position.z = spot[1], spot[2], spot[3]
            rotation.x, rotation.y, rotation.z = 0.0, spot[4], 0.0
            return
        end

        -- position x, y, z (z is up), then the direction looked: pitch, yaw
        local now = os.clock()
        local game = { position.x, position.y, position.z, rotation.x, rotation.y }
        -- A camera at the very middle of the world is one the game hasn't put anywhere yet, and it's on the floor:
        -- it's never held or kept.
        if math.abs(game[1]) < 1 and math.abs(game[2]) < 1 and math.abs(game[3]) < 1 then
            if not shown then
                return
            end
            game = shown
        end
        if not shown then
            shown, sample, sample_at, moved_at, changed, kept = game, game, now, now, false, false
        end

        -- Measured over a short span, not per call: this runs once for each eye.
        if now - sample_at >= SAMPLE then
            if is_moving(game, sample, now - sample_at) then
                moved_at, changed = now, true
            end
            sample, sample_at = game, now
        end

        if MODES[mode] == "cuts" then
            cut_to(game, now)
        end

        local yaw = shown[5] + turn
        local heading = math.rad(yaw)
        -- Right of the way you face is a quarter turn on from it.
        position.x = shown[1] + math.cos(heading) * forward - math.sin(heading) * side
        position.y = shown[2] + math.sin(heading) * forward + math.cos(heading) * side
        position.z = shown[3] + height
        -- Level: the game's tilt and roll would tip the room and the menus.
        rotation.x, rotation.y, rotation.z = tilt, yaw, 0.0
    end
)

local function press(button)
    follow_table()
    if menu_spot() then
        if button == X then
            uevr.params.vr.recenter_view() -- your head, not the menu's place
        end
        return
    end
    if button == Y then
        mode = mode == 1 and 2 or 1 -- "off" is for Setup only: easy to choose by accident here
        shown = nil
    elseif button == UP then
        height = height + STEP_MOVE
    elseif button == DOWN then
        height = height - STEP_MOVE
    elseif button == LEFT then
        turn = turn - STEP_TURN
    elseif button == RIGHT then
        turn = turn + STEP_TURN
    elseif button == RB then
        forward = forward + STEP_MOVE
    elseif button == LB then
        forward = forward - STEP_MOVE
    elseif button == LT then
        side = side - STEP_MOVE
    elseif button == RT then
        side = side + STEP_MOVE
    elseif button == TILT_UP then
        tilt = math.min(tilt + STEP_TILT, 60.0)
    elseif button == TILT_DOWN then
        tilt = math.max(tilt - STEP_TILT, -60.0)
    elseif button == B then
        height, turn, forward, side = 0.0, 0.0, 0.0, 0.0
        tilt = 0.0
    elseif button == X then
        uevr.params.vr.recenter_view()
        shown = nil -- and take the game's view as it is now
        -- And it becomes the map's spot.
        local map = rawget(_G, "VRTM_level")
        if map then
            MENU_SPOTS[map] = nil
        end
        -- Nothing to save, and saving would pin this table to the position it happens to have now.
        if current then
            return
        end
    end
    tilts[current or 0] = tilt
    if tilt ~= 0 then
        log("tilt " .. tilt)
    end
    log(string.format("%s, height %.0f, turn %.0f, forward %.0f, side %.0f%s", MODES[mode], height, turn, forward, side,
        current and string.format(", table %d", current) or ""))
    -- A table has its own position only once something was changed on it.
    places[current or 0] = { mode, height, turn, forward, side }
end

local BUTTONS = { UP, DOWN, LEFT, RIGHT, LB, RB, B, X, Y, LT, RT }
local ALL = UP | DOWN | LEFT | RIGHT | LB | RB | B | X | Y
local held = 0

-- The Quest controllers have no Back button: their camera buttons are read from the controllers
-- themselves, while the Menu button or the left stick is held.
local THUMB_HOLD = 0.5 -- seconds, so a stick clicked while nudging does nothing
local STICK_ON, STICK_OFF = 20000, 12000 -- out of 32767
local thumb_since

local placing, switched = false, false
local function quest_held(state)
    local vr = uevr.params.vr
    if not vr.is_using_controllers or not vr.is_using_controllers() then
        thumb_since = nil
        return nil
    end
    local left, right = vr.get_left_joystick_source(), vr.get_right_joystick_source()
    local function down(name, source)
        return vr.is_action_active(vr.get_action_handle("/actions/default/in/" .. name), source)
    end

    local now = os.clock()
    if down("JoystickClick", left) then
        thumb_since = thumb_since or now
        if not switched and now - thumb_since >= THUMB_HOLD then
            placing, switched = not placing, true
            log(placing and "placing with the Quest controllers" or "done placing")
        end
    else
        thumb_since, switched = nil, false
    end
    -- UEVR itself reports Back once the Menu button has been held for half a second.
    local menu = (state.Gamepad.wButtons & BACK) ~= 0
        and (down("SystemButton", left) or down("SystemButton", right))
    if not menu and not placing then
        return nil
    end

    local pressed = 0
    local function add(is_down, bit)
        if is_down then
            pressed = pressed | bit
        end
    end
    local function pushed(value, bit)
        add(value > ((held & bit) ~= 0 and STICK_OFF or STICK_ON), bit)
    end
    local x, y = state.Gamepad.sThumbRX or 0, state.Gamepad.sThumbRY or 0
    pushed(y, UP)
    pushed(-y, DOWN)
    pushed(-x, LEFT)
    pushed(x, RIGHT)
    add(down("Grip", left), LB)
    add(down("Grip", right), RB)
    add(down("Trigger", left), LT)
    add(down("Trigger", right), RT)
    add(down("AButtonRight", right), X)
    add(down("BButtonRight", right), Y)
    add(down("JoystickClick", right), B)

    -- None of it is for the game.
    for _, field in ipairs({ "wButtons", "bLeftTrigger", "bRightTrigger", "sThumbLX", "sThumbLY", "sThumbRX",
        "sThumbRY" }) do
        if state.Gamepad[field] then
            state.Gamepad[field] = 0
        end
    end
    return pressed
end

uevr.sdk.callbacks.on_xinput_get_state(function(retval, user_index, state)
    if user_index ~= 0 then
        return
    end

    local buttons = state.Gamepad.wButtons
    local quest = quest_held(state)
    local now_held = quest or 0
    if not quest and (buttons & BACK) ~= 0 then
        now_held = buttons & ALL
        -- The game mustn't act on a button that's placing you.
        state.Gamepad.wButtons = buttons & ~ALL
        for trigger, bit in pairs({ bLeftTrigger = LT, bRightTrigger = RT }) do
            local pulled = state.Gamepad[trigger]
            if pulled then
                if pulled > TRIGGER then
                    now_held = now_held | bit
                end
                state.Gamepad[trigger] = 0
            end
        end
    end

    for _, button in ipairs(BUTTONS) do
        if (now_held & button) ~= 0 and (held & button) == 0 then
            press(button)
        end
    end
    held = now_held
end)

-- The keyboard, when turned on in Setup. UEVR 1.05 has no key events for scripts, so this asks the
-- game's player controller which keys are down. The game still sees them too.
local KEYS = {
    { "NumPadEight", UP },
    { "NumPadTwo", DOWN },
    { "NumPadFour", LT },
    { "NumPadSix", RT },
    { "NumPadSeven", RB },
    { "NumPadOne", LB },
    { "NumPadNine", TILT_UP },
    { "NumPadThree", TILT_DOWN },
    { "NumPadFive", X },
    { "NumPadZero", B },
    { "Decimal", Y },
}

if KEYBOARD then
    local key, broken
    local down = {}
    local function poll()
        if not key then
            local struct = uevr.api:find_uobject("ScriptStruct /Script/InputCore.Key")
            if not struct then
                return
            end
            key = StructObject.new(struct)
        end
        local controller = uevr.api:get_player_controller(0)
        if not controller then
            return
        end
        for _, entry in ipairs(KEYS) do
            key.KeyName = entry[1]
            local now = controller:IsInputKeyDown(key)
            if now and not down[entry[1]] then
                press(entry[2])
            end
            down[entry[1]] = now
        end
    end

    uevr.sdk.callbacks.on_pre_engine_tick(function()
        if broken then
            return
        end
        local ok, problem = pcall(poll)
        if not ok then
            broken = true
            log("keyboard stopped: " .. tostring(problem))
        end
    end)
end

-- Worded unlike a press, so the app doesn't take these starting values for a change.
log("loaded in " .. MODES[mode] .. " mode" .. (KEYBOARD and ", with the keyboard" or ""))
