using VrTableManager.Services;

/// <summary>
/// The Pinball FX / M Lua scripts, run in a real Lua 5.4 against a stand-in for what UEVR 1.05 gives a
/// script. This checks the scripts' own logic; it can't show that the game's objects answer as expected.
/// </summary>
static class ZenScriptChecks
{
    // A pretend game: a table list, a running game, a few mesh components, and the callbacks UEVR calls.
    const string FakeUevr = """
        T, LOG, CALLBACKS, RECENTERED = 0, {}, { view = {}, pad = {}, tick = {} }, 0
        os = { clock = function() return T end }
        function check(ok, what) if not ok then error(what, 2) end end

        local next_address = 0
        local function fname(text) return { to_string = function() return text end } end
        function new(class, full, props, outer)
            next_address = next_address + 1
            local address = next_address
            local object = props or {}
            object.get_address = function() return address end
            object.get_full_name = function() return full end
            object.get_fname = function() return fname(full:match("[^ .:]+$") or full) end
            object.get_outer = function() return outer end
            object.get_class = function() return class end
            object.is_a = function(_, other) return class == other end
            return object
        end
        local function class(name)
            local c = { get_fname = function() return fname(name) end }
            local address = -#name - math.random(1000000)
            c.get_address = function() return address end
            c.get_super_struct = function() return nil end
            return c
        end

        STATIC, SKINNED = class("StaticMeshComponent"), class("SkinnedMeshComponent")
        local MANAGER, MESH = class("PFXPlayRoomCabinetManager"), class("StaticMesh")

        local function component(name, visible, hidden, actor_hidden)
            local actor = new(class("Actor"), "Actor /Game/Map.Map:Level." .. name .. "Actor", { bHidden = actor_hidden })
            actor.SetActorHiddenInGame = function(self, value) self.bHidden = value end
            local mesh = new(MESH, "StaticMesh /Game/Meshes/" .. name .. "." .. name)
            mesh.GetBounds = function() return { Origin = { x = 0, y = 0, z = 1 }, BoxExtent = { x = 2, y = 3, z = 4 } } end
            local c = new(STATIC, "StaticMeshComponent /Game/Map.Map:Level." .. name,
                { StaticMesh = mesh, bVisible = visible, bHiddenInGame = hidden }, actor)
            c.SetVisibility = function(self, value) self.bVisible = value end
            c.SetHiddenInGame = function(self, value) self.bHiddenInGame = value end
            c.K2_GetComponentLocation = function() return { x = 10, y = 20, z = 30 } end
            c.K2_GetComponentScale = function() return { x = 1, y = 1, z = 1 } end
            return c
        end

        PLAYFIELD = component("Playfield", true, false, false)
        LEGS = component("CabinetLegs", false, false, false)
        RAMP = component("Ramp", true, true, true)
        OBJECTS = { PLAYFIELD, LEGS, RAMP,
            new(MANAGER, "PFXPlayRoomCabinetManager /Game/PlayRoom.Manager", { DefaultCabinet = LEGS }) }

        local function info(id, short) return { PITId = id, ShortName = fname(short), Name = fname(short .. " 100% table") } end
        ACTIVE, HAS_TABLE, LEVEL = info(53, "Dino"), true, "DinoMap"
        local tables = { info(1, "First"), ACTIVE }
        local holder = {
            GetTablesNum = function() return #tables end,
            GetTableInfoByIndex = function(_, i) return tables[i + 1] end,
            GetActiveTable = function() return ACTIVE end,
            GetActiveTableCtxID = function() return ACTIVE.PITId end,
        }
        local handler = { HasTable = function() return HAS_TABLE end }
        ENGINE = { GameInstance = { m_TableInfoHolder = holder, m_GameHandler = handler } }

        local world = { get_fname = function() return fname(LEVEL) end }
        local level = { get_outer = function() return world end }
        local controller = {
            get_outer = function() return level end,
            PlayerCameraManager = { GetCameraLocation = function() return { x = 1, y = 2, z = 3 } end },
        }

        local function add(list) return function(fn) list[#list + 1] = fn end end
        uevr = {
            params = {
                functions = { log_info = function(text)
                    -- Like UEVR, treat it as a format string.
                    check(not text:gsub("%%%%", ""):find("%%"), "unescaped % in: " .. text)
                    LOG[#LOG + 1] = text:gsub("%%%%", "%%")
                end },
                vr = { recenter_view = function() RECENTERED = RECENTERED + 1 end },
            },
            sdk = { callbacks = {
                on_early_calculate_stereo_view_offset = add(CALLBACKS.view),
                on_xinput_get_state = add(CALLBACKS.pad),
                on_pre_engine_tick = add(CALLBACKS.tick),
            } },
            api = {
                get_engine = function() return ENGINE end,
                get_player_controller = function() return controller end,
                find_uobject = function(_, name)
                    return ({ ["Class /Script/Engine.StaticMeshComponent"] = STATIC,
                        ["Class /Script/Engine.SkinnedMeshComponent"] = SKINNED })[name]
                end,
                get_uobject_array = function()
                    return {
                        get_object_count = function() return #OBJECTS end,
                        get_object = function(_, i) return OBJECTS[i + 1] end,
                    }
                end,
            },
        }

        function tick(seconds)
            T = T + (seconds or 0.02)
            for _, fn in ipairs(CALLBACKS.tick) do fn() end
        end

        -- The view the headset would get when the game's camera is at height 500. view(0) is a camera at the
        -- middle of the world.
        function view(z)
            T = T + 1
            local position, rotation = { x = 0, y = 0, z = z or 500 }, { x = 0, y = 0, z = 0 }
            LAST, LAST_TURN = position, rotation
            for _, fn in ipairs(CALLBACKS.view) do fn(nil, 0, 100, position, rotation, false) end
            return position.z
        end

        -- Holds Back and presses a button, then lets go. Returns what the game still saw.
        function press(button)
            local state = { Gamepad = { wButtons = 0x0020 | button } }
            for _, fn in ipairs(CALLBACKS.pad) do fn(0, 0, state) end
            local seen = state.Gamepad.wButtons
            for _, fn in ipairs(CALLBACKS.pad) do fn(0, 0, { Gamepad = { wButtons = 0 } }) end
            return seen
        end

        function logged(text, from)
            for i = from or 1, #LOG do
                if LOG[i]:find(text, 1, true) then return true end
            end
            return false
        end
        """;

    // UEVR's VR controllers. quest(down, pad) is one XInput poll: `down` lists what is pressed as
    // "left Trigger" and so on, and the state is what UEVR makes of it before the scripts see it.
    const string FakeQuest = """
        USING, DOWN = true, {}
        local vr = uevr.params.vr
        vr.is_using_controllers = function() return USING end
        vr.get_left_joystick_source = function() return "left" end
        vr.get_right_joystick_source = function() return "right" end
        vr.get_action_handle = function(path) return path:match("^/actions/default/in/(%a+)$") end
        vr.is_action_active = function(action, source) return DOWN[source .. " " .. action] == true end

        function quest(down, pad)
            pad = pad or {}
            T = T + 0.02
            DOWN = {}
            local state = { Gamepad = { wButtons = pad.buttons or 0, bLeftTrigger = pad.lt or 0, bRightTrigger = 0,
                sThumbLX = 0, sThumbLY = 0, sThumbRX = pad.rx or 0, sThumbRY = pad.ry or 0 } }
            local g = state.Gamepad
            local buttons = { ["left Grip"] = 0x0100, ["right Grip"] = 0x0200, ["right AButtonRight"] = 0x1000,
                ["left JoystickClick"] = 0x0040, ["right JoystickClick"] = 0x0080 }
            for _, name in ipairs(down) do
                DOWN[name] = true
                if USING then
                    g.wButtons = g.wButtons | (buttons[name] or 0)
                    if name == "left Trigger" then g.bLeftTrigger = 255 end
                    if name == "right Trigger" then g.bRightTrigger = 255 end
                elseif name == "left JoystickClick" then
                    g.wButtons = g.wButtons | 0x0040 -- the pad's own
                end
            end
            for _, fn in ipairs(CALLBACKS.pad) do fn(0, 0, state) end
            return g
        end
        """;

    static KeraLua.Lua Start(params string[] scripts)
    {
        var lua = new KeraLua.Lua { Encoding = System.Text.Encoding.UTF8 };
        Do(lua, FakeUevr);
        foreach (var script in scripts)
        {
            lua.PushString(script);
            lua.SetGlobal("SCRIPT");
            Do(lua, "assert(load(SCRIPT))()");
        }

        return lua;
    }

    static void Do(KeraLua.Lua lua, string code)
    {
        if (lua.DoString(code))
        {
            throw new InvalidOperationException(lua.ToString(-1));
        }
    }

    static string Log(KeraLua.Lua lua)
    {
        // As UEVR writes it to log.txt.
        Do(
            lua,
            "ALL = '' for _, l in ipairs(LOG) do ALL = ALL .. '[info] [Plugin] ' .. l .. '\\r\\n' end"
        );
        lua.GetGlobal("ALL");
        var text = lua.ToString(-1);
        lua.Pop(1);
        return text;
    }

    static (bool, string) Scenario(string name, Func<bool> run)
    {
        try
        {
            return (run(), name);
        }
        catch (Exception e)
        {
            return (false, $"{name}: {e.Message}");
        }
    }

    // A table's parts for the cabinet script. part.shown is what SetVisibility last made it. WIDGETS are the
    // game's score display images; INTRO_BOUNDS the intro cabinet mesh's size, when it can be read.
    private const string CabinetGame = """
        SPAWNED, LOADED, WIDGETS = {}, {}, {}
        Vector3f = { new = function(x, y, z) return { x = x, y = y, z = z } end }
        StructObject = { new = function() return { Rotation = {} } end }
        local none = { x = 0, y = 0, z = 0 }
        local function part(name, at, origin, extent)
            return {
                get_full_name = function()
                    return "StaticMeshComponent /Game/Tables/T/Map.Map.PersistentLevel." .. name .. ".Mesh0"
                end,
                K2_GetComponentLocation = function() return at end,
                K2_GetComponentRotation = function() return none end,
                GetMaterial = function() return nil end,
                SetVisibility = function(self, shown) self.shown = shown end,
                StaticMesh = { name = name, GetBounds = function() return { Origin = origin, BoxExtent = extent } end },
            }
        end
        local parts = {
            part("playfield_obj", { x = 1, y = 6, z = 0 }, none, { x = 32, y = 63, z = 0 }),
            part("cabinet_sidewall_left", { x = -30, y = 24, z = 14 }, none, { x = 0, y = 54, z = 14 }),
            part("cabinet_sidewall_right", { x = 32, y = 19, z = 14 }, none, { x = 1, y = 59, z = 14 }),
            part("backbox", { x = 0, y = -56, z = 40 }, none, { x = 38, y = 1, z = 9 }),
            part("cabinet", { x = 1, y = 10, z = 16 }, none, { x = 34, y = 70, z = 16 }),
        }
        -- Swaps the table's parts for others.
        local function only(...)
            for i = #parts, 1, -1 do parts[i] = nil end
            for i, each in ipairs({ ... }) do parts[i] = each end
        end
        -- The intro room blueprint's parts, there once it has been loaded.
        local blueprint = {
            get_full_name = function()
                return "StaticMeshComponent /Game/Tables/T/Cabinet/BP_Cabinet_T.BP_Cabinet_T_C.Cabinet_GEN_VARIABLE"
            end,
            StaticMesh = { name = "intro", GetBounds = function() return INTRO_BOUNDS end },
            GetNumMaterials = function() return 1 end,
            GetMaterial = function() return "art" end,
        }
        local statics = {
            BeginDeferredActorSpawnFromClass = function(_, _, class, transform)
                if MANAGER and class == MANAGER.class then return MANAGER end
                local made = { at = transform.Translation, turn = transform.Rotation, size = transform.Scale3D }
                SPAWNED[#SPAWNED + 1] = made
                return {
                    K2_SetActorLocation = function(_, at) made.at = at end,
                    SetActorScale3D = function(_, size) made.size = size end,
                    StaticMeshComponent = {
                        SetMobility = function() end,
                        SetStaticMesh = function(_, mesh) made.mesh = mesh end,
                        SetMaterial = function(_, _, material) made.material = material end,
                        CreateDynamicMaterialInstance = function()
                            return {
                                SetTextureParameterValue = function(_, _, picture) made.picture = picture end,
                                SetVectorParameterValue = function() end,
                                SetScalarParameterValue = function() end,
                            }
                        end,
                    },
                }
            end,
            FinishSpawningActor = function() end,
        }
        local loader = { GetAsset = function(_, data)
            LOADED[#LOADED + 1] = data.PackageName
            if not CAN_LOAD then return nil end
            if data.AssetName == "BP_CabinetManager_C" then return MANAGER and MANAGER.class end
            if data.AssetName == "BP_Cabinet_T_C" then parts[#parts + 1] = blueprint end
            return { name = data.AssetName, get_class = function() return {} end }
        end }
        local function cdo(object) return { get_class_default_object = function() return object end } end

        uevr.api = {
            get_engine = function() return { GameViewport = { World = {} } } end,
            find_uobject = function(_, name)
                if name == "Class /Script/Engine.StaticMeshComponent" then
                    return { get_objects_matching = function() return parts end }
                end
                if name == "Class /Script/Engine.GameplayStatics" then return cdo(statics) end
                if name == "Class /Script/AssetRegistry.AssetRegistryHelpers" then return cdo(loader) end
                if name == "Class /Script/UMG.UserWidget" then
                    return { get_objects_matching = function() return WIDGETS end }
                end
                if name == "Class /Script/Engine.TextureRenderTarget2D" then
                    return { get_objects_matching = function() return {} end }
                end
                if name:find("^StaticMesh ") or name:find("^BlueprintGeneratedClass ") or name:find("^PFXPlayRoom") then return nil end
                return name
            end,
        }
        VRTM_table_id, VRTM_level = 59, "Map"
        """;

    public static IEnumerable<(bool, string)> Run(string root)
    {
        var table = ZenScripts.ScriptText(ZenScripts.TableScript);
        var inventory = ZenScripts.ScriptText(ZenScripts.InventoryScript);
        var camera = ZenScripts.CameraScriptText(
            new ZenCamera { Height = 10 },
            false,
            new Dictionary<int, ZenCamera> { [53] = new() { Height = 100 } }
        );

        yield return Scenario(
            "the table script logs the loaded table and the game's table list",
            () =>
            {
                using var lua = Start(table);
                Do(
                    lua,
                    """
                    tick(2) tick(2)
                    check(logged("VRTM table: 53 Dino | has=true ctx=53 level=DinoMap name=Dino 100% table"), "table line")
                    check(logged("VRTM tables: 1 First") and logged("VRTM tables: 53 Dino"), "list")
                    check(VRTM_table_id == 53, "id")
                    local lines = #LOG
                    tick(2)
                    check(#LOG == lines, "logs again with nothing changed")
                    HAS_TABLE, LEVEL = false, "PlayRoom"
                    tick(2)
                    check(logged("VRTM table: none | has=false ctx=53 level=PlayRoom"), "menu")
                    check(VRTM_table_id == nil, "id kept in the menu")
                    -- Reported once it has looked 150 times, about 30 seconds.
                    ENGINE = nil
                    for i = 1, 149 do tick(2) end
                    check(not logged("no table list found"), "missing game objects reported at once")
                    tick(2)
                    check(logged("no table list found"), "missing game objects aren't reported")
                    """
                );
                var names = ZenCamera.TableNamesFromLog(Log(lua));
                return names.Count == 2 && names[53] == "Dino" && names[1] == "First";
            }
        );

        yield return Scenario(
            "the camera follows the table: each keeps its own position, and the menus keep the game's",
            () =>
            {
                using var lua = Start(camera, table);
                Do(
                    lua,
                    """
                    -- The menus are in the PlayRoom map. Their view is fixed once kept (after 3 seconds), so the
                    -- presses there come before that.
                    check(view() == 510, "menu height")
                    tick(2)
                    check(view() == 600, "table 53's height")
                    press(0x0001) -- up
                    check(view() == 610, "moved on the table")
                    press(0x4000) -- X only recenters
                    HAS_TABLE, LEVEL = false, "PlayRoom" tick(2)
                    check(view() == 510, "back to the menu height")
                    press(0x0002) -- down
                    check(view() == 500, "moved in the menu")
                    HAS_TABLE, LEVEL = true, "DinoMap" tick(2)
                    check(view() == 610, "the table kept its change")
                    ACTIVE = { PITId = 7, ShortName = ACTIVE.ShortName, Name = ACTIVE.Name } tick(2)
                    check(view() == 500, "a table without its own uses the game's")
                    HAS_TABLE, LEVEL = false, "PlayRoom" tick(2)
                    press(0x0001)
                    HAS_TABLE, LEVEL = true, "DinoMap" tick(2)
                    check(view() == 510, "a table only visited keeps following the game's")
                    press(0x0002) HAS_TABLE, LEVEL = false, "PlayRoom" tick(2)
                    check(view() == 510, "a table's change leaked into the menus")
                    press(0x0002)
                    """
                );
                var log = Log(lua);
                var tables = ZenCamera.TablesFromLog(log);
                return ZenCamera.FromLog(log)!.Height == 0
                    && tables.Count == 2
                    && tables[53].Height == 110
                    && tables[7].Height == 0;
            }
        );

        yield return Scenario(
            "a slow drift isn't followed, and menus and tables each keep one view",
            () =>
            {
                using var lua = Start(ZenScripts.CameraScriptText(new ZenCamera(), false));
                Do(
                    lua,
                    """
                    check(view(500) == 500, "start")
                    for i = 1, 8 do check(view(500 + 10 * i) == 500, "followed a slow drift") end
                    view(900) view(900)
                    check(view(900) == 900, "a real move isn't taken")

                    VRTM_in_menu = true
                    for i = 1, 5 do view(900) end
                    view(1500) view(1500)
                    check(view(1500) == 900, "the menu view moved")
                    press(0x4000)
                    check(view(1500) == 1500, "recenter doesn't take the view again")

                    VRTM_in_menu, VRTM_table_id = false, 3
                    view(100) view(100)
                    check(view(100) == 100, "the table's opening move isn't followed")
                    for i = 1, 10 do view(100) end
                    view(700) view(700)
                    check(view(700) == 100, "the table view moved")

                    -- Right of straight ahead is +y; the triggers move, and the game doesn't see them.
                    for _, fn in ipairs(CALLBACKS.pad) do
                        local state = { Gamepad = { wButtons = 0x0020, bLeftTrigger = 0, bRightTrigger = 255 } }
                        fn(0, 0, state)
                        check(state.Gamepad.bRightTrigger == 0, "the game saw the trigger")
                    end
                    view(700)
                    check(math.abs(LAST.y - 10) < 0.01 and math.abs(LAST.x) < 0.01, "not moved right")
                    """
                );
                var table = ZenCamera.TablesFromLog(Log(lua));
                return table[3].Side == 10;
            }
        );

        yield return Scenario(
            "the startup and loading screens' views aren't kept into the menus",
            () =>
            {
                using var lua = Start(ZenScripts.CameraScriptText(new ZenCamera(), false));
                Do(
                    lua,
                    """
                    VRTM_in_menu, VRTM_level = true, "StartupScreen"
                    for i = 1, 8 do view(20) end
                    VRTM_level = "PlayRoom"
                    check(view(300) == 300, "still at the startup screen's view")
                    for i = 1, 5 do view(300) end
                    view(900) view(900)
                    check(view(900) == 300, "the menu view moved")
                    VRTM_level = "LevelTransitionMap"
                    for i = 1, 8 do view(40) end
                    view(400) view(400)
                    check(view(400) == 400, "kept a loading screen's view")
                    """
                );
                return true;
            }
        );

        yield return Scenario(
            "every menu in a map is seen from its spot, which is saved; presses there only recenter",
            () =>
            {
                using var lua = Start(ZenScripts.CameraScriptText(new ZenCamera(), false));
                Do(
                    lua,
                    """
                    VRTM_in_menu, VRTM_level = true, "PlayRoom"
                    for i = 1, 5 do view(300) end
                    view(900) view(900)
                    check(view(900) == 300, "a menu's camera move was followed")
                    VRTM_in_menu, VRTM_table_id, VRTM_level = false, 3, "Map"
                    view(40) view(40) view(40)
                    VRTM_in_menu, VRTM_table_id, VRTM_level = true, nil, "PlayRoom"
                    check(view(900) == 300, "not back at the spot after a table")
                    local lines = #LOG
                    press(0x0001) press(0x0008) press(0x2000) -- up, turn, undo
                    press(0x4000)
                    check(RECENTERED == 1, "X didn't recenter")
                    for i = 1, 3 do view(700) end
                    check(view(700) == 300 and LAST_TURN.y == 0, "a press moved the menu's view")
                    check(#LOG == lines, "a press in the menu was saved")
                    """
                );
                var spot = ZenCamera.SpotsFromLog(Log(lua))["PlayRoom"];
                var next = ZenScripts.CameraScriptText(
                    new ZenCamera(),
                    false,
                    null,
                    new Dictionary<string, ZenSpot> { ["PlayRoom"] = spot }
                );
                using var again = Start(next);
                Do(
                    again,
                    "VRTM_in_menu, VRTM_level = true, 'PlayRoom' check(view(20) == 300, 'the saved spot isnt used')"
                );
                return spot.Z == 300;
            }
        );

        yield return Scenario(
            "Pinball FX's main menu is always seen from a fixed spot; a spot at the middle of the world is dropped",
            () =>
            {
                var spots = new Dictionary<string, ZenSpot>(
                    ZenCameraStore.Spots(new AppSettings(), ZenGames.PinballFx)
                )
                {
                    ["Floor"] = new(0, 0, 0, 90),
                };
                var text = ZenScripts.CameraScriptText(new ZenCamera(), false, null, spots);
                using var lua = Start(text);
                Do(
                    lua,
                    """
                    VRTM_in_menu, VRTM_level = true, "PlayRoom"
                    check(view(20) == 193 and LAST.x == 104 and LAST.y == 328, "not at the main menu's spot")
                    check(LAST_TURN.y == -105 and LAST_TURN.x == 0, "not facing the main menu")
                    VRTM_level = "Floor"
                    check(view(20) == 20, "used a spot at the middle of the world")
                    """
                );
                return text.Contains("[\"PlayRoom\"] = { 104, 328, 193, -105 }")
                    && !text.Contains("Floor")
                    && !ZenCameraStore
                        .Spots(new AppSettings(), ZenGames.PinballM)
                        .ContainsKey("PlayRoom");
            }
        );

        yield return Scenario(
            "a camera at the middle of the world is never held or kept",
            () =>
            {
                using var lua = Start(ZenScripts.CameraScriptText(new ZenCamera(), false));
                Do(
                    lua,
                    """
                    VRTM_in_menu, VRTM_level = true, "PlayRoom"
                    for i = 1, 5 do check(view(0) == 0, "moved a camera the game hasn't placed") end
                    check(view(300) == 300, "held the middle of the world")
                    for i = 1, 5 do view(300) end
                    check(view(0) == 300, "went to the middle of the world")
                    VRTM_in_menu, VRTM_table_id, VRTM_level = false, 3, "Map"
                    for i = 1, 5 do view(0) end
                    """
                );
                var spots = ZenCamera.SpotsFromLog(Log(lua));
                return spots["PlayRoom"].Z == 300 && spots.Values.All(s => s.Z != 0);
            }
        );

        yield return Scenario(
            "the cabinet script puts the intro room's cabinet, with the table's art, round a table",
            () =>
            {
                using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                Do(
                    lua,
                    "CAN_LOAD = true\n"
                        + CabinetGame
                        + """

                        tick(0) tick(5) tick(5)
                        check(#SPAWNED == 1, "made " .. #SPAWNED)
                        local made = SPAWNED[1]
                        check(made.mesh.name == "intro" and made.material == "art", "not the table's cabinet")
                        check(made.turn.X > 0, "the slope isn't levelled")
                        check(made.size.y > 1.05, "not stretched to the table's length")
                        check(made.size.x < 1.05, "wider than the table's side walls call for")
                        check(made.at.z < -80 and made.at.y > 10, "not lined up on the playfield")
                        check(parts[4].shown == false, "the table's speaker panel is still floating there")
                        -- The standing view: above the playfield and back from it.
                        check(VRTM_stand and VRTM_stand[1] == 1 and VRTM_stand[2] == 135 and VRTM_stand[3] == 58,
                            "no standing view")

                        -- Losing the table for a moment isn't leaving it.
                        VRTM_table_id = nil tick(1) tick(1)
                        VRTM_table_id = 59 tick(1) tick(5)
                        check(#SPAWNED == 1 and VRTM_stand, "a short loss of the table made it again")
                        VRTM_table_id = nil tick(1) tick(3)
                        check(VRTM_stand == nil, "the standing view outlived the table")
                        VRTM_table_id = 59 tick(1) tick(5)
                        check(#SPAWNED == 2, "a second visit got no cabinet")
                        """
                );
                return Log(lua).Contains("VRTM cabinet: placed")
                    && !Log(lua).Contains("VRTM art: failed");
            }
        );

        yield return Scenario(
            "on a table with a found playfield the camera shows the standing view",
            () =>
            {
                using var lua = Start(
                    ZenScripts.CameraScriptText(new ZenCamera { Height = 10 }, false),
                    ZenScripts.ScriptText(ZenScripts.CabinetScript)
                );
                Do(
                    lua,
                    "CAN_LOAD = true\n"
                        + CabinetGame
                        + """

                        VRTM_in_menu = false
                        check(view(500) == 510, "not the game's view before the playfield is found")
                        tick(0) tick(5)
                        view(500)
                        check(math.abs(LAST.x - 1) < 0.01 and math.abs(LAST.y - 135) < 0.01 and LAST.z == 68,
                            "not the standing view")
                        check(LAST_TURN.y == -90, "not facing the table")
                        press(0x0001) -- up
                        check(view(500) == 78, "the standing view can't be raised")
                        """
                );
                return true;
            }
        );

        yield return Scenario(
            "the cabinet script has the intro room's manager put the table's art on the cabinet",
            () =>
            {
                using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                Do(
                    lua,
                    "CAN_LOAD = true\n"
                        + CabinetGame
                        + """

                        MANAGER = { class = { name = "manager",
                            find_function = function(_, name) return name == "SetCabinetByTableID" or nil end } }
                        function MANAGER:SetCabinetByTableID(id, skip_save)
                            ASKED, SKIPPED = id, skip_save
                            local actor = { get_full_name = function() return "BP_Cabinet_T_C /Game/Map.Map.Level.Custom_1" end }
                            self.CustomCabinet = actor
                            -- A cabinet whose outer mesh isn't in the CabinetMesh property.
                            parts[#parts + 1] = {
                                get_full_name = function() return "StaticMeshComponent /Game/Map.Map.Level.Custom_1.Cabinet" end,
                                get_fname = function() return { to_string = function() return "Cabinet" end } end,
                                get_outer = function() return actor end,
                                StaticMesh = { name = "dressed" },
                                GetNumMaterials = function() return 1 end,
                                GetMaterial = function()
                                    return { name = "x-men art",
                                        get_full_name = function() return "MaterialInstanceDynamic /Engine/Art_0" end }
                                end,
                            }
                        end
                        tick(0) tick(5) tick(0.1)
                        check(ASKED == 59 and SKIPPED == true, "asked wrongly")
                        tick(2) tick(2)
                        check(#SPAWNED == 1 and SPAWNED[1].mesh.name == "dressed", "not the dressed cabinet")
                        check(SPAWNED[1].material.name == "x-men art", "not its art")
                        check(parts[5].shown == false and parts[2].shown == true and parts[3].shown == true,
                            "not only the outer walls hidden")
                        """
                );
                return Log(lua).Contains("VRTM cabinet: placed the dressed");
            }
        );

        yield return Scenario(
            "a cabinet manager without SetCabinetByTableID (Pinball M) isn't made; the intro cabinet is used",
            () =>
            {
                using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                Do(
                    lua,
                    "CAN_LOAD = true\n"
                        + CabinetGame
                        + """

                        MANAGER = { class = { name = "manager", find_function = function() return nil end } }
                        tick(0) tick(5)
                        check(#SPAWNED == 1 and SPAWNED[1].mesh.name == "intro", "not the intro cabinet")
                        """
                );
                return Log(lua).Contains("has no SetCabinetByTableID");
            }
        );

        yield return Scenario(
            "Y on a table moves and sizes the score display with the sticks, but not while Back is held",
            () =>
            {
                using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                Do(
                    lua,
                    "CAN_LOAD = true\n"
                        + CabinetGame
                        + """

                        local score = { get_full_name = function() return "TextureRenderTarget2D /Engine/Transient.Score" end,
                            Blueprint_GetSizeX = function() return 512 end, Blueprint_GetSizeY = function() return 128 end }
                        WIDGETS[1] = { get_full_name = function() return "WBP_RenderTarget_C /Engine/Transient.Display" end,
                            ImageWidget = { Brush = { ResourceObject = score } } }
                        local function pad(buttons, rx, ly)
                            local state = { Gamepad = { wButtons = buttons, sThumbRX = rx or 0, sThumbRY = 0, sThumbLX = 0,
                                sThumbLY = ly or 0 } }
                            for _, callback in ipairs(CALLBACKS.pad) do callback(0, 0, state) end
                            return state.Gamepad
                        end
                        tick(0) tick(5) tick(0.1) tick(0.1)
                        check(#SPAWNED == 2 and SPAWNED[2].picture == score, "the score display isn't in the backbox")
                        local display = SPAWNED[2]
                        local x, wide = display.at.x, display.size.x

                        check(pad(0x8020).wButtons == 0x8020, "took Y from the camera script with Back held")
                        check(not logged("VRTM dmd: adjusting"), "adjusting with Back held")
                        check(pad(0x8000).wButtons == 0, "the game saw Y")
                        check(logged("VRTM dmd: adjusting"), "Y didn't start adjusting")
                        local seen = pad(0x1000, 32767, 32767)
                        check(seen.wButtons == 0 and seen.sThumbRX == 0, "the game saw the sticks while adjusting")
                        tick(0.1)
                        check(display.at.x > x and display.size.x > wide, "the sticks didn't move and size it")
                        pad(0) pad(0x8000)
                        check(logged("VRTM dmd: kept, right 0.8"), "Y didn't keep it")
                        """
                );
                return true;
            }
        );

        yield return Scenario(
            "the cabinet script builds a frame when the intro cabinet won't load",
            () =>
            {
                using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                Do(
                    lua,
                    "CAN_LOAD = false\n"
                        + CabinetGame
                        + """

                        -- The shapes are already loaded; the table's cabinet is not.
                        local all = uevr.api.find_uobject
                        uevr.api.find_uobject = function(self, name)
                            if name:find("BasicShapes") then return { name = "shape" } end
                            return all(self, name)
                        end
                        tick(0) tick(5)
                        -- The game is asked for each: the cabinet manager, the table's cabinet, the plain cabinet,
                        -- and the two shapes.
                        check(#LOADED == 5, "tried to load " .. #LOADED)
                        check(#SPAWNED == 9, "made " .. #SPAWNED)
                        """
                );
                return Log(lua).Contains("VRTM cabinet: built a frame, 9 of 9 parts");
            }
        );

        yield return Scenario(
            "an unfamiliar table's playfield and side walls are found by their shape, the visible playfield first",
            () =>
            {
                using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                Do(
                    lua,
                    "CAN_LOAD = true\n"
                        + CabinetGame
                        + """

                        local thin, wall = { x = 32, y = 63, z = 1 }, { x = 1, y = 60, z = 10 }
                        only(
                            part("coll_playfield_doom", { x = 1, y = 300, z = 0 }, none, thin),
                            part("SM_Doom_Playfield", { x = 1, y = 6, z = 0 }, none, thin),
                            part("Doom_SideWall_L", { x = -33, y = 6, z = 10 }, none, wall),
                            part("Doom_SideWall_R", { x = 35, y = 6, z = 10 }, none, wall),
                            part("Doom_SideWall_Top", { x = 60, y = 6, z = 30 }, none, wall))
                        tick(0) tick(5)
                        check(#SPAWNED == 1, "made " .. #SPAWNED)
                        check(VRTM_stand and VRTM_stand[2] == 135, "not stood at the visible playfield")
                        check(SPAWNED[1].at.x == 1, "not between the side walls")
                        """
                );
                return Log(lua).Contains("VRTM cabinet: playfield middle 1, 6, 0");
            }
        );

        yield return Scenario(
            "a table's own rails and cabinet body are hidden, not its side panels, inside, toppers or scenery",
            () =>
            {
                using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                Do(
                    lua,
                    "CAN_LOAD = true\n"
                        + CabinetGame
                        + """

                        local small = { x = 2, y = 2, z = 2 }
                        local hidden, kept = {}, {}
                        for _, name in ipairs({ "cabinet_frame", "metal_sidewall_top_5", "pinball_cab", "S_Taxi_Cabinet",
                            "obj_cabinet", "cabinet_metal_rail" }) do
                            hidden[name] = part(name, none, none, small)
                            parts[#parts + 1] = hidden[name]
                        end
                        for _, name in ipairs({ "S_Taxi_Cabinet_Topper", "topper_cabinet_frame", "obj_cabinet_inside",
                            "cabinet_lamps", "coll_cabinet_wall", "street_building" }) do
                            kept[name] = part(name, none, none, small)
                            parts[#parts + 1] = kept[name]
                        end
                        tick(0) tick(5)
                        for name, each in pairs(hidden) do check(each.shown == false, name .. " still shows") end
                        for name, each in pairs(kept) do check(each.shown == nil, name .. " was hidden") end
                        check(parts[2].shown == true and parts[3].shown == true, "the side panels were hidden")
                        """
                );
                return true;
            }
        );

        yield return Scenario(
            "the cabinet is fitted to an older Williams playfield, and to a cabinet mesh of another size",
            () =>
            {
                // Only a playfield, so the fit comes from it alone.
                const string fit = """

                    only(part("playfield_obj", { x = 0, y = 0, z = 0 }, none, PLAYFIELD_HALF))
                    tick(0) tick(5)
                    check(#SPAWNED == 1, "made " .. #SPAWNED)
                    WIDE, LONG = SPAWNED[1].size.x, SPAWNED[1].size.y
                    """;
                (double, double) Fitted(string setup)
                {
                    using var lua = Start(ZenScripts.ScriptText(ZenScripts.CabinetScript));
                    Do(lua, "CAN_LOAD = true\n" + CabinetGame + setup + fit);
                    lua.GetGlobal("WIDE");
                    var wide = lua.ToNumber(-1);
                    lua.GetGlobal("LONG");
                    var length = lua.ToNumber(-1);
                    lua.Pop(2);
                    return (wide, length);
                }

                const string modern = "\nPLAYFIELD_HALF = { x = 32, y = 63, z = 0 }";
                var (modernWide, modernLong) = Fitted(modern);
                // About 52 x 106 cm, not 64 x 126.
                var (oldWide, oldLong) = Fitted("\nPLAYFIELD_HALF = { x = 26, y = 53, z = 0 }");
                var (sameWide, _) = Fitted(
                    modern
                        + "\nINTRO_BOUNDS = { Origin = { x = 0, y = 4, z = 96 }, BoxExtent = { x = 38, y = 75, z = 96 } }"
                );
                // A mesh a fifth wider than the intro cabinet's has more room inside.
                var (widerWide, widerLong) = Fitted(
                    modern
                        + "\nINTRO_BOUNDS = { Origin = { x = 0, y = 4, z = 96 }, BoxExtent = { x = 45.6, y = 75, z = 96 } }"
                );
                return Math.Abs(modernWide - 1) < 0.01
                    && Math.Abs(modernLong - 1) < 0.01
                    && Math.Abs(oldWide - 54.0 / 66) < 0.01
                    && Math.Abs(oldLong - 106.0 / 126) < 0.01
                    && Math.Abs(sameWide - modernWide) < 0.001
                    && Math.Abs(widerWide - 66 / (66 * 1.2)) < 0.01
                    && Math.Abs(widerLong - 1) < 0.01;
            }
        );

        yield return Scenario(
            "a table's opening moves aren't followed, and its resting view is kept for next time",
            () =>
            {
                using var lua = Start(ZenScripts.CameraScriptText(new ZenCamera(), false));
                Do(
                    lua,
                    """
                    VRTM_in_menu, VRTM_level = true, "PlayRoom"
                    for i = 1, 5 do view(300) end
                    VRTM_level = "MARVEL_X-Men"
                    local start = view(40)
                    for i = 1, 6 do check(view(100 * i) == start, "followed the camera before the table was reported") end
                    VRTM_in_menu, VRTM_table_id = false, 59
                    check(view(800) == start, "took a view the moment the table was reported")
                    view(800) view(800) view(800)
                    check(view(800) == 800, "the resting view isn't taken")
                    check(view(20) == 800, "moved after it was taken")
                    """
                );
                var spot = ZenCamera.SpotsFromLog(Log(lua))["MARVEL_X-Men"];
                var next = ZenScripts.CameraScriptText(
                    new ZenCamera(),
                    false,
                    null,
                    new Dictionary<string, ZenSpot> { ["MARVEL_X-Men"] = spot }
                );
                using var again = Start(next);
                Do(
                    again,
                    "VRTM_in_menu, VRTM_level = true, 'MARVEL_X-Men' check(view(20) == 800, 'the saved view isnt used')"
                );
                return spot.Z == 800;
            }
        );

        yield return Scenario(
            "without the table script the camera behaves as before",
            () =>
            {
                using var lua = Start(camera);
                Do(
                    lua,
                    "check(view() == 510, 'height') press(0x0001) check(view() == 520, 'moved')"
                );
                var log = Log(lua);
                return ZenCamera.FromLog(log)!.Height == 20
                    && ZenCamera.TablesFromLog(log).Count == 0;
            }
        );

        yield return Scenario(
            "the inventory script does nothing until asked, then lists the meshes and cabinet objects",
            () =>
            {
                using var lua = Start(inventory);
                Do(
                    lua,
                    """
                    local lines = #LOG
                    tick() tick()
                    check(#LOG == lines, "did something unasked")
                    check(press(0x0010) == 0x0020, "the game saw Start")
                    for i = 1, 5 do tick() end
                    check(logged("start, level=DinoMap table=nil nil objects=4"), "header")
                    check(logged("camera at (1, 2, 3)"), "camera")
                    check(logged("component StaticMeshComponent /Game/Map.Map:Level.CabinetLegs"), "component")
                    check(logged("visible=false hiddenInGame=false"), "visibility")
                    check(logged("at (10, 20, 30) scale (1.00, 1.00, 1.00) mesh box (2, 3, 4)"), "bounds")
                    check(logged("object PFXPlayRoomCabinetManager"), "manager")
                    check(logged("DefaultCabinet = StaticMeshComponent"), "manager's cabinet")
                    check(logged("done, 3 mesh components (2 hidden), 1 cabinet or playroom objects"), "summary")
                    """
                );
                return true;
            }
        );

        yield return Scenario(
            "hidden parts are shown one at a time or all at once, and put back as they were",
            () =>
            {
                using var lua = Start(inventory);
                Do(
                    lua,
                    """
                    local function as_before()
                        return LEGS.bVisible == false and LEGS.bHiddenInGame == false
                            and RAMP.bVisible == true and RAMP.bHiddenInGame == true
                            and RAMP:get_outer().bHidden == true
                    end
                    local function ticks() for i = 1, 4 do tick() end end
                    press(0x0080) ticks()
                    check(logged("1/2 showing StaticMeshComponent /Game/Map.Map:Level.CabinetLegs"), "cabinet parts first")
                    check(LEGS.bVisible == true, "legs shown")
                    press(0x0080) ticks()
                    check(LEGS.bVisible == false and RAMP.bHiddenInGame == false and RAMP:get_outer().bHidden == false, "next")
                    press(0x0040) ticks()
                    check(as_before(), "restore one")
                    press(0x0040) ticks()
                    check(LEGS.bVisible and not RAMP.bHiddenInGame, "show all")
                    press(0x0040) ticks()
                    check(as_before(), "restore all")

                    -- A part destroyed since the scan must be left alone.
                    local gone = OBJECTS[2]
                    OBJECTS[2] = OBJECTS[1]
                    press(0x0040) ticks()
                    check(gone.bVisible == false, "touched a destroyed part")
                    press(0x0040) ticks()

                    -- On another map the old scan is thrown away.
                    OBJECTS[2], LEVEL = gone, "Other"
                    local from = #LOG + 1
                    press(0x0080) ticks() ticks()
                    check(logged("2 hidden parts found", from), "rescan")
                    """
                );
                return true;
            }
        );

        var quest = ZenScripts.ScriptText(ZenScripts.QuestScript);
        // In either order: UEVR doesn't promise which script's callback runs first.
        foreach (
            var (first, second, order) in new[]
            {
                (camera, quest, "camera first"),
                (quest, camera, "Quest first"),
            }
        )
        {
            yield return Scenario(
                $"Quest controllers: triggers flip, and the camera moves with Menu or the left stick held ({order})",
                () =>
                {
                    using var lua = Start(first, second);
                    Do(lua, FakeQuest);
                    Do(
                        lua,
                        """
                        local s = quest({})
                        check(s.wButtons == 0 and s.bLeftTrigger == 0, "something from nothing")
                        s = quest({ "left Trigger" })
                        check(s.wButtons == 0x0100 and s.bLeftTrigger == 0, "left trigger isn't the left flipper")
                        s = quest({ "right Trigger", "left Grip" })
                        check(s.wButtons == 0x0300 and s.bRightTrigger == 0, "grip and trigger don't both flip")
                        s = quest({ "right AButtonRight" }, { ry = -32767 })
                        check(s.wButtons == 0x1000 and s.sThumbRY == -32767, "A or the plunger changed")

                        check(view() == 510, "start")
                        -- A short click of the left stick is the game's.
                        s = quest({ "left JoystickClick", "left Trigger" })
                        check(s.wButtons == 0x0140, "a click stopped the flippers")
                        T = T + 0.6
                        s = quest({ "left JoystickClick" }, { ry = 32767 })
                        check(s.wButtons == 0 and s.sThumbRY == 0, "the game saw the camera buttons")
                        check(view() == 520, "not raised")
                        quest({ "left JoystickClick" }, { ry = 15000 }) -- still held
                        check(view() == 520, "a wavering stick stepped twice")
                        quest({ "left JoystickClick" })
                        s = quest({ "left JoystickClick", "right Trigger", "left Trigger", "right Grip" })
                        check(s.wButtons == 0 and s.bLeftTrigger == 0 and s.bRightTrigger == 0, "flipped while moving")
                        quest({})
                        -- Placing stays on after letting go, until the stick is held in again.
                        s = quest({ "right AButtonRight" }) -- A recenters while placing
                        check(s.wButtons == 0, "placing ended on letting go")
                        quest({ "left JoystickClick" })
                        T = T + 0.6
                        quest({ "left JoystickClick" })
                        quest({})
                        check(logged("VRTM camera: done placing"), "placing didn't end")

                        -- Menu: a tap is Start, which UEVR sends after letting go.
                        check(quest({}, { buttons = 0x0010 }).wButtons == 0x0010, "no pause")
                        s = quest({ "left SystemButton" }, { buttons = 0x0020, rx = 32767 })
                        check(s.wButtons == 0 and s.sThumbRX == 0, "the game saw Back")
                        view()
                        quest({})
                        quest({ "left SystemButton", "right JoystickClick" }, { buttons = 0x0020 })
                        check(view() == 500, "right stick click didn't undo")
                        """
                    );
                    var moved = Log(lua);
                    return moved.Contains("height 20, turn 0, forward 10, side 0")
                        && moved.Contains("height 20, turn 15, forward 10, side 0");
                }
            );
        }

        yield return Scenario(
            "a gamepad is left alone while the Quest controllers are put down",
            () =>
            {
                using var lua = Start(camera, quest);
                Do(lua, FakeQuest);
                Do(
                    lua,
                    """
                    USING = false
                    local s = quest({ "left Trigger", "left JoystickClick" }, { lt = 255 })
                    T = T + 1
                    s = quest({ "left Trigger", "left JoystickClick" }, { lt = 255 })
                    check(s.bLeftTrigger == 255 and s.wButtons == 0x0040, "the pad was changed")
                    check(press(0x0001) == 0x0020, "Back on a pad stopped working")
                    check(view() == 520, "pad didn't move the camera")
                    -- Controllers just used, but the trigger pulled is the pad's.
                    USING = true
                    s = quest({}, { lt = 255 })
                    check(s.bLeftTrigger == 255 and s.wButtons == 0, "a pad's trigger was made a flipper")
                    """
                );
                return true;
            }
        );

        var questConfig = Path.Combine(root, "zen-quest", "config.txt");
        var questBackup = Path.Combine(root, "zen-quest", "config.vrtm-original.txt");
        UevrPinballProfile.ApplyTo(questConfig, questBackup, questControllers: true);
        var on = File.ReadAllLines(questConfig);
        UevrPinballProfile.ApplyTo(questConfig, questBackup);
        var off = File.ReadAllLines(questConfig);
        yield return (
            on.Contains("VR_ControllersAllowed=true")
                && on.Contains("VR_DPadShifting=false")
                && on.Count(l => l.StartsWith("VR_ControllersAllowed=")) == 1
                && off.Contains("VR_ControllersAllowed=false")
                && on.Contains("FrameworkConfig_MenuOpen=false")
                && on.Contains("FrameworkConfig_RememberMenuState=true")
                && off.Contains("FrameworkConfig_RememberMenuState=true"),
            "Quest controllers can be turned off again in UEVR, and UEVR's menu starts closed either way"
        );

        var defaults = new AppSettings();
        var cabinetProfile = Path.Combine(root, "zen-cabinet");
        ZenScripts.ApplyFixed(cabinetProfile, ZenScripts.CabinetScript, true);
        yield return (
            typeof(AppSettings).GetProperty("ZenTableDetection") == null
                && defaults.ZenQuestControllers
                && typeof(AppSettings).GetProperty("ZenCameraKeys") == null
                && typeof(AppSettings).GetProperty("ZenVrPanels") == null
                && typeof(AppSettings).GetProperty("ZenSteadyCamera") == null
                && typeof(AppSettings).GetProperty("ApplyPinballUevrProfile") == null
                && !defaults.ZenTableInventory
                && File.ReadAllText(
                    Path.Combine(cabinetProfile, "scripts", ZenScripts.CabinetScript)
                ) == ZenScripts.ScriptText(ZenScripts.CabinetScript),
            "Quest controllers, the keyboard and the DMD are on by default, the diagnostics off; the cabinet script installs"
        );

        var graphics = Path.Combine(root, "zen-graphics");
        var graphicsConfig = Path.Combine(graphics, "config.txt");
        var userScript = Path.Combine(graphics, "user_script.txt");
        Directory.CreateDirectory(graphics);
        File.WriteAllLines(
            graphicsConfig,
            ["OpenXR_ResolutionScale=1.000000", "VR_EnableGUI=true"]
        );
        ZenGraphics.ApplyTo(graphics, 120, "dlaa", "0.5");
        var withScale = File.ReadAllLines(graphicsConfig);
        var commands = File.ReadAllLines(userScript);
        ZenGraphics.ApplyTo(graphics, 0, "", "");
        var leftAsIs = File.ReadAllLines(graphicsConfig).SequenceEqual(withScale);
        var removed = !File.Exists(userScript);
        File.WriteAllText(userScript, "r.Mine 1");
        ZenGraphics.ApplyTo(graphics, 0, "off", "");
        yield return (
            withScale.SequenceEqual(["OpenXR_ResolutionScale=1.200000", "VR_EnableGUI=true"])
                && commands[0].StartsWith("# Written by VR Table Manager")
                && commands.Contains("r.NGX.DLAA.Enable 1")
                && commands.Contains("r.ScreenPercentage 100")
                && commands.Contains("r.Tonemapper.Sharpen 0.5")
                && leftAsIs
                && removed
                && File.ReadAllText(userScript) == "r.Mine 1",
            "picture settings go into UEVR's config.txt and user_script.txt; a hand-written user_script.txt stays"
        );

        var profile = Path.Combine(root, "zen-table-scripts");
        var scripts = Path.Combine(profile, "scripts");
        ZenScripts.ApplyFixed(profile, ZenScripts.TableScript, true);
        var installed = File.ReadAllText(Path.Combine(scripts, ZenScripts.TableScript)) == table;
        ZenScripts.ApplyFixed(profile, ZenScripts.TableScript, false);
        ZenScripts.Apply(
            profile,
            true,
            tables: new Dictionary<int, ZenCamera> { [3] = new() { Turn = 15 } }
        );
        ZenScripts.Apply(profile, true);
        yield return (
            installed
                && !File.Exists(Path.Combine(scripts, ZenScripts.TableScript))
                && !Directory.EnumerateFiles(scripts, "*.bak").Any(),
            "the table script is installed and removed, and changed table positions leave no .bak"
        );

        var settingsPath = Path.Combine(profile, "settings.json");
        var settings = AppSettings.LoadFrom(settingsPath);
        var logPath = Path.Combine(profile, "log.txt");
        File.WriteAllText(
            logPath,
            "[Plugin] VRTM tables: 53 Dino\r\n[Plugin] VRTM camera: cuts, height 40, turn 0, forward 0, table 53\r\n"
        );
        ZenCameraStore.ImportFromLog(settings, ZenGames.PinballFx, profile);
        var loaded = AppSettings.LoadFrom(settingsPath);
        var kept =
            ZenCameraStore.Tables(loaded, ZenGames.PinballFx)[53].Height == 40
            && ZenCameraStore.TableNames(loaded, ZenGames.PinballFx)[53] == "Dino"
            && ZenCameraStore.Get(loaded, ZenGames.PinballFx).Height == 0;
        ZenCameraStore.ForgetTables(settings, ZenGames.PinballFx);
        File.SetLastWriteTimeUtc(logPath, DateTime.UtcNow.AddMinutes(-1));
        ZenCameraStore.ImportFromLog(settings, ZenGames.PinballFx, profile);
        yield return (
            kept
                && ZenCameraStore.Tables(settings, ZenGames.PinballFx).Count == 0
                && ZenCameraStore
                    .Tables(AppSettings.LoadFrom(settingsPath), ZenGames.PinballFx)
                    .Count == 0,
            "table positions are saved from the log, and forgotten for good"
        );
    }
}
