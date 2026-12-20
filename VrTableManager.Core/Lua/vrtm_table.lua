-- VR Table Manager: which table is loaded in Pinball FX / Pinball M.
-- Installed by the app before each VR launch when "detect the table" is ticked on Setup.
--
-- A few times a second this asks the game which table is active and writes it to UEVR's log when it changes:
--   VRTM table: <id> <short name> | has=<a table is loaded> ctx=<active id> level=<map> name=<name>
--   VRTM table: none | ...
-- and lists every table the game knows, once ("VRTM tables: <id> <short name>"). The camera script
-- reads the VRTM_table_id it sets here, to keep a position per table. Nothing in the game is changed.
--
-- It looks inside the game's objects, so UEVR has to search them as the game starts.

local INTERVAL = 0.2 -- seconds between looks: the cabinet waits on this
local MOST_TABLES = 500

local function log(text)
    -- UEVR treats the text as a format string.
    text = tostring(text):gsub("[\r\n]+", " "):gsub("%%", "%%%%")
    uevr.params.functions.log_info(text)
end

-- A value the game may not have: nil instead of an error.
local function try(get)
    local ok, value = pcall(get)
    if ok then
        return value
    end
    return nil
end

local function text_of(name)
    return name and try(function()
        -- The game's names can end in "_" and a number that differs from one read to the next.
        return (name:to_string():gsub("[|\r\n]", " "):gsub("_%-?%d+$", ""))
    end)
end

local listed, last_line, next_at, misses, complained = false, nil, 0, 0, {}

local function complain(problem)
    problem = tostring(problem)
    if not complained[problem] then
        complained[problem] = true
        log("VRTM table: problem: " .. problem)
    end
end

-- Where the game keeps its table list and its running game.
local function find_parts()
    local engine = uevr.api:get_engine()
    local instance = engine and engine.GameInstance
    if not instance then
        return nil
    end

    local holder = try(function()
        return instance.m_TableInfoHolder
    end) or try(function()
        return instance.TableContentManager.TableInfoHolder
    end)
    local handler = try(function()
        return instance.m_GameHandler
    end) or try(function()
        return instance.PfxGameHandler
    end)
    return engine, instance, holder, handler
end

local function list_tables(holder)
    local count = try(function()
        return holder:GetTablesNum()
    end)
    if not count or count <= 0 then
        return
    end

    listed = true
    log("VRTM tables: the game knows " .. count)
    for index = 0, math.min(count, MOST_TABLES) - 1 do
        local info = try(function()
            return holder:GetTableInfoByIndex(index)
        end)
        local id = info and try(function()
            return info.PITId
        end)
        if id then
            local short = text_of(try(function()
                return info.ShortName
            end))
            log("VRTM tables: " .. id .. " " .. (short or "?"))
        end
    end
end

local function look()
    local engine, instance, holder, handler = find_parts()
    if not holder then
        VRTM_table_id, VRTM_table_name, VRTM_in_menu, VRTM_level = nil, nil, nil, nil
        misses = misses + 1
        if misses == 150 then
            local chain, class = {}, instance and try(function()
                return instance:get_class()
            end)
            while class and #chain < 10 do
                chain[#chain + 1] = text_of(class:get_fname()) or "?"
                class = class:get_super_struct()
            end
            complain("no table list found; game instance is " .. (#chain > 0 and table.concat(chain, " < ") or "missing"))
        end
        return
    end

    if not listed then
        list_tables(holder)
    end

    local has = handler and try(function()
        return handler:HasTable()
    end)
    local active = try(function()
        return holder:GetActiveTableCtxID()
    end)
    local info = try(function()
        return holder:GetActiveTable()
    end)
    local id = info and try(function()
        return info.PITId
    end)
    local short = info and text_of(try(function()
        return info.ShortName
    end))
    local name = info and text_of(try(function()
        return info.Name
    end))
    local level = text_of(try(function()
        -- The player controller sits in the map's persistent level, inside the world named after the map.
        return uevr.api:get_player_controller(0):get_outer():get_outer():get_fname()
    end))

    -- Unknown "has" counts as loaded: better a wrong position than never a table.
    local playing = has ~= false and id ~= nil and id > 0
    VRTM_table_id = playing and id or nil
    VRTM_table_name = playing and short or nil
    VRTM_level = level
    -- Only a plain "no table": a game that can't say mustn't hold the view as if in the menus.
    VRTM_in_menu = has == false

    local line = string.format("VRTM table: %s | has=%s ctx=%s level=%s name=%s",
        playing and (id .. " " .. (short or "?")) or "none",
        tostring(has), tostring(active), tostring(level), tostring(name))
    if line ~= last_line then
        last_line = line
        log(line)
    end
end

uevr.sdk.callbacks.on_pre_engine_tick(function()
    local now = os.clock()
    if now < next_at then
        return
    end
    next_at = now + INTERVAL

    local ok, problem = pcall(look)
    if not ok then
        VRTM_table_id, VRTM_table_name, VRTM_in_menu, VRTM_level = nil, nil, nil, nil
        complain(problem)
        next_at = now + 10
    end
end)

log("VRTM table: script loaded")
