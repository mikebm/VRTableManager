-- VR Table Manager: steady camera for Pinball FX / Pinball M.
-- Installed by the app before each VR launch; a changed copy is kept as vrtm_camera.lua.bak.
--
-- The game flies its camera about (zooming onto a table, moving round the menu room), which in a
-- headset moves the whole room and the menus with it, and each menu tab's camera tilts its own way.
-- This holds the view still, keeps it level, and lets you place yourself. Hold Back on a gamepad:
--   Y                 change how the camera behaves: cuts, locked, off
--   D-pad up / down   raise / lower yourself
--   D-pad left/right  turn
--   LB / RB           move back / forward
--   X                 recenter on where your head is facing
--   B                 undo your height, turn and move
--
-- With the keyboard turned on in Setup (Num Lock on): keypad 8 / 2 raise and lower, 4 / 6 turn,
-- 9 / 3 move forward and back, 5 recenters, 0 undoes, 7 changes the mode.
--
--   cuts    hold the view while the game's camera is moving, then jump to where it stops
--   locked  hold the view as it is now
--   off     the game's own camera
-- This runs before UEVR adds your head movement, so looking around always works.
--
-- With table detection turned on in Setup (vrtm_table.lua), each table keeps its own position: what
-- you change while a table is loaded is that table's, what you change in the menus is everywhere else.

local MODES = { "cuts", "locked", "off" }

local MOVE_SPEED = 25.0 -- game units (about cm) per second that count as the camera moving
local TURN_SPEED = 10.0 -- degrees per second that count as turning
local SETTLE = 0.35 -- seconds still before jumping to the new view
local SAMPLE = 0.05 -- seconds between speed measurements
local STEP_MOVE = 10.0 -- game units per press
local STEP_TURN = 15.0 -- degrees per press

local UP, DOWN, LEFT, RIGHT = 0x0001, 0x0002, 0x0004, 0x0008
local BACK, LB, RB, B, X, Y = 0x0020, 0x0100, 0x0200, 0x2000, 0x4000, 0x8000

-- UEVR 1.05 gives scripts no json or file access. The app writes your saved placement into the two
-- lines below before each launch, and reads changes back from the log lines this script writes.
local START_MODE, START_HEIGHT, START_TURN, START_FORWARD = "cuts", 0, 0, 0
local KEYBOARD = false
-- Saved positions by table id, as { mode, height, turn, forward }.
local TABLE_PLACES = {}

local mode = 1
for index, name in ipairs(MODES) do
    if name == START_MODE then
        mode = index
    end
end
local height, turn, forward = START_HEIGHT, START_TURN, START_FORWARD

local shown, sample, sample_at, moved_at

-- Positions by table id, with 0 for no table.
local places = { [0] = { mode, height, turn, forward } }
for id, place in pairs(TABLE_PLACES) do
    for index, name in ipairs(MODES) do
        if name == place[1] then
            places[id] = { index, place[2], place[3], place[4] }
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
    mode, height, turn, forward = place[1], place[2], place[3], place[4]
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

uevr.sdk.callbacks.on_early_calculate_stereo_view_offset(
    function(device, view_index, world_to_meters, position, rotation, is_double)
        follow_table()
        if MODES[mode] == "off" then
            return
        end

        -- position x, y, z (z is up), then the direction looked: pitch, yaw
        local now = os.clock()
        local current = { position.x, position.y, position.z, rotation.x, rotation.y }
        if not shown then
            shown, sample, sample_at, moved_at = current, current, now, now
        end

        -- Measured over a short span, not per call: this runs once for each eye.
        if now - sample_at >= SAMPLE then
            if is_moving(current, sample, now - sample_at) then
                moved_at = now
            end
            sample, sample_at = current, now
        end

        if MODES[mode] == "cuts" and now - moved_at >= SETTLE then
            shown = current
        end

        local yaw = shown[5] + turn
        local heading = math.rad(yaw)
        position.x = shown[1] + math.cos(heading) * forward
        position.y = shown[2] + math.sin(heading) * forward
        position.z = shown[3] + height
        -- Level: the game's tilt and roll would tip the room and the menus.
        rotation.x, rotation.y, rotation.z = 0.0, yaw, 0.0
    end
)

local function press(button)
    follow_table()
    if button == Y then
        mode = mode % #MODES + 1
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
    elseif button == B then
        height, turn, forward = 0.0, 0.0, 0.0
    elseif button == X then
        uevr.params.vr.recenter_view()
        -- Nothing to save, and saving would pin this table to the position it happens to have now.
        if current then
            return
        end
    end
    log(string.format("%s, height %.0f, turn %.0f, forward %.0f%s", MODES[mode], height, turn, forward,
        current and string.format(", table %d", current) or ""))
    -- A table has its own position only once something was changed on it.
    places[current or 0] = { mode, height, turn, forward }
end

local BUTTONS = { UP, DOWN, LEFT, RIGHT, LB, RB, B, X, Y }
local ALL = UP | DOWN | LEFT | RIGHT | LB | RB | B | X | Y
local held = 0
uevr.sdk.callbacks.on_xinput_get_state(function(retval, user_index, state)
    if user_index ~= 0 then
        return
    end

    local buttons = state.Gamepad.wButtons
    local now_held = 0
    if (buttons & BACK) ~= 0 then
        now_held = buttons & ALL
        -- The game mustn't act on a button that's placing you.
        state.Gamepad.wButtons = buttons & ~ALL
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
    { "NumPadSeven", Y },
    { "NumPadEight", UP },
    { "NumPadTwo", DOWN },
    { "NumPadFour", LEFT },
    { "NumPadSix", RIGHT },
    { "NumPadNine", RB },
    { "NumPadThree", LB },
    { "NumPadFive", X },
    { "NumPadZero", B },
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
