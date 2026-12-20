-- VR Table Manager: Quest (VR) controllers for Pinball FX / Pinball M.
-- Installed by the app before each VR launch when Quest controllers are turned on in Setup; a changed
-- copy is kept as vrtm_quest.lua.bak.
--
-- UEVR 1.05 already turns the controllers into a gamepad: grips are LB / RB, triggers LT / RT, the
-- right A / B buttons A / X, the left X / Y buttons B / Y, the sticks and their clicks as they are,
-- and the left Menu button Start (tapped) or Back (held). This makes the triggers flip too, by giving
-- the game LB / RB for them. A real gamepad's triggers are left as they are.

local LB, RB = 0x0100, 0x0200
local TRIGGERS = {
    { "get_left_joystick_source", "bLeftTrigger", LB },
    { "get_right_joystick_source", "bRightTrigger", RB },
}

uevr.sdk.callbacks.on_xinput_get_state(function(retval, user_index, state)
    local vr = uevr.params.vr
    -- False with the controllers turned off in UEVR, or put down for half a minute.
    if user_index ~= 0 or not vr.is_using_controllers() then
        return
    end
    local trigger = vr.get_action_handle("/actions/default/in/Trigger")
    for _, side in ipairs(TRIGGERS) do
        local source, field, shoulder = side[1], side[2], side[3]
        -- Nothing to do when the camera script has already taken the press.
        if (state.Gamepad[field] or 0) > 0 and vr.is_action_active(trigger, vr[source]()) then
            state.Gamepad.wButtons = state.Gamepad.wButtons | shoulder
            state.Gamepad[field] = 0
        end
    end
end)

uevr.params.functions.log_info("VRTM quest: loaded")
