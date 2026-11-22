local scripts = {}
local handlers = {}
local owner
local source_load = load

local function checked_result(succeeded, ...)
    if not succeeded then error((...), 3) end
    return ...
end

for _, name in ipairs({
    '__aar_read_script', '__aar_report', '__aar_encode_json', '__aar_decode_json', 'GetClassJSONData', 'SetClassJSONData',
    '__aar_character', '__aar_room', '__aar_points', '__aar_set_points', '__aar_period',
    '__aar_activity', '__aar_trait', '__aar_lover', '__aar_encounter_counter',
    '__aar_encounter_compatibility', 'AddCard', 'KickCard'
}) do
    local native = _G[name]
    _G[name] = function(...) return checked_result(native(...)) end
end

-- The supplemental triggers use the Windows Lua 5.3 random sequence for their decisions.
local random_seed = os.time() & 0xffffffff
local function windows_random()
    random_seed = (random_seed * 214013 + 2531011) & 0xffffffff
    return (random_seed >> 16) & 0x7fff
end

function math.randomseed(seed)
    seed = assert(tonumber(seed), 'math.randomseed requires a number') + 0.0
    random_seed = (seed < 0 and math.ceil(seed) or math.floor(seed)) & 0xffffffff
    windows_random()
end

function math.random(...)
    local fraction = windows_random() / 32768
    local count = select('#', ...)
    if count == 0 then return fraction end
    assert(count <= 2, 'wrong number of arguments')

    local first, second = ...
    local lower = count == 1 and 1 or math.tointeger(first)
    local upper = math.tointeger(count == 1 and first or second)
    assert(lower and upper, 'math.random requires integer bounds')
    assert(lower <= upper, 'interval is empty')
    assert(lower >= 0 or upper <= math.maxinteger + lower, 'interval too large')
    return math.floor(fraction * ((upper - lower) + 1.0)) + lower
end

local function split_text(input, delimiter)
    delimiter = delimiter or '%s+'
    if delimiter == '' then return {input} end

    local parts = {}
    local start = 1
    while true do
        local first, last = input:find(delimiter, start)
        if not first then break end
        if last < first then error('split delimiter must consume characters') end
        parts[#parts + 1] = input:sub(start, first - 1)
        start = last + 1
    end
    if start <= #input then parts[#parts + 1] = input:sub(start) end
    if #parts == 1 and parts[1] == '' then return {} end
    return parts
end

local helper_modules = {
    json = function() return {encode = __aar_encode_json, decode = __aar_decode_json} end,
    ['pl.text'] = function() return {split = split_text} end
}

package.loadlib = nil
package.searchers[3] = function(name)
    return helper_modules[name]
end
package.searchers[4] = nil
package.searchers[2] = function(name)
    local bytes, filename = __aar_read_script(name)
    if not bytes then return '\n\tno portable Lua script ' .. name end
    if bytes:sub(1, 3) == '\239\187\191' then bytes = bytes:sub(4) end
    if bytes:sub(1, 1) == '#' then bytes = bytes:sub(bytes:find('\n', 1, true) or #bytes + 1) end
    local chunk, failure = source_load(bytes, '@' .. filename, 't')
    if not chunk then error(failure) end
    return chunk, filename
end

on = setmetatable({}, {
    __newindex = function(_, event, callback)
        assert(owner, 'event handlers can be installed only on module load')
        handlers[event] = handlers[event] or {}
        table.insert(handlers[event], {owner, callback})
    end
})

exe_type = 'play'
log = setmetatable({}, {__index = function() return function() end end})

function mod_load_config(config, options)
    setmetatable(options, {__index = config, __newindex = config})
    for _, option in ipairs(options) do
        if option[1] and options[option[1]] == nil then
            options[option[1]] = option[2]
        end
    end
end

function __aar_load_scripts(names)
    for name in names:gmatch('[^\n]+') do
        owner = name
        local ok, exported = xpcall(require, debug.traceback, name)
        owner = nil
        if ok then
            if type(exported) == 'table' and type(exported.load) == 'function' then
                scripts[#scripts + 1] = {name, exported}
            end
        else
            __aar_report(name, exported)
            -- DEVIATION: AA2U retains callbacks registered before a failed load; AAReborn discards them. Reason: an incomplete script cannot provide its trigger contract.
            for _, callbacks in pairs(handlers) do
                for index = #callbacks, 1, -1 do
                    if callbacks[index][1] == name then table.remove(callbacks, index) end
                end
            end
        end
    end

    for _, script in ipairs(scripts) do
        local ok, failure = xpcall(script[2].load, debug.traceback, {script[1]})
        if not ok then __aar_report(script[1], failure) end
    end
end

function __aar_dispatch(event, carried, ...)
    for _, entry in ipairs(handlers[event] or {}) do
        local ok, returned = xpcall(entry[2], debug.traceback, carried, ...)
        if ok then
            -- AA2U keeps the previous value when a handler returns nil or false.
            carried = returned or carried
        else
            __aar_report(entry[1], returned)
        end
    end
    return carried
end

function __aar_has_event(event)
    return handlers[event] ~= nil and #handlers[event] > 0
end

function set_class_key(key, value)
    return SetClassJSONData(key, require('json').encode(value))
end

function get_class_key(key)
    return require('json').decode(GetClassJSONData(key))
end

local encounter_counters = {
    m_totalH = 0, m_vaginalH = 1, m_analH = 2, m_condomsUsed = 3,
    m_climaxCount = 4, m_simultaneousClimax = 5, m_totalCum = 6, m_cumInVagina = 7,
    m_cumInAnal = 8, m_cumSwallowed = 9, m_riskyCum = 11, m_cherry = 13
}

local npc_data
local npc_fields = {
    __eq = function(left, right)
        return left.seat == right.seat
    end,
    __index = function(actor, name)
        if name ~= 'm_target' then return nil end
        local _, _, target = __aar_activity(actor.seat)
        if target >= 0 then return npc_data(target) end
    end
}

npc_data = function(seat)
    return setmetatable({seat = seat}, npc_fields)
end

function GetCharInstData(seat)
    local present, forename, surname = __aar_character(seat)
    if not present then return nil end

    seat = tonumber(seat)
    local card = {m_forename = forename, m_surname = surname}
    function card:m_traitBools(index) return __aar_trait(seat, index) end
    function card:m_hCompatibility(other, ...) return __aar_encounter_compatibility(seat, other, ...) end

    local status = {m_npcStatus = setmetatable({}, {__index = function(_, name)
        if name == 'm_status' then
            local _, movement = __aar_activity(seat)
            return movement
        end
    end})}
    for name, kind in pairs(encounter_counters) do
        status[name] = function(_, other, ...) return __aar_encounter_counter(seat, other, kind, ...) end
    end

    local character = {m_seat = seat, m_charData = card, m_characterStatus = status, m_npcData = npc_data(seat)}
    function character:m_lovers(other) return __aar_lover(seat, other) end
    function character:GetActivity()
        local action, _, _, room = __aar_activity(seat)
        return {m_currConversationId = action, m_currRoomTarget = room, m_thisChar = self}
    end

    local instance = {m_char = character}
    function instance:GetCurrentRoom() return __aar_room(self.m_char.m_seat) end
    function instance:GetLoveTowards(other) return __aar_points(self.m_char.m_seat, other.m_char.m_seat, 0) end
    function instance:GetLikeTowards(other) return __aar_points(self.m_char.m_seat, other.m_char.m_seat, 1) end
    function instance:GetDislikeTowards(other) return __aar_points(self.m_char.m_seat, other.m_char.m_seat, 2) end
    function instance:GetHateTowards(other) return __aar_points(self.m_char.m_seat, other.m_char.m_seat, 3) end
    function instance:SetPointsTowards(other, love, like, dislike, hate, spare)
        __aar_set_points(self.m_char.m_seat, other.m_char.m_seat, love, like, dislike, hate, spare)
    end
    return instance
end

function GetGameTimeData()
    return {currentPeriod = __aar_period()}
end

function __aar_move(seat, movement, action, room, target, subject)
    if not __aar_has_event('move') then return '' end
    local instance = GetCharInstData(seat)
    if not instance then return '' end

    local function activity(other)
        if other < 0 then return nil end
        local member = GetCharInstData(other)
        return member and member.m_char:GetActivity()
    end

    local function activity_seat(actor)
        if type(actor) ~= 'table' or type(actor.m_thisChar) ~= 'table' then return -1 end
        return math.tointeger(actor.m_thisChar.m_seat) or -1
    end

    local params = {
        movementType = movement, conversationId = action & 0xffffffff, roomTarget = room & 0xffffffff,
        target1 = activity(target), target2 = activity(subject), unknown2 = 1
    }
    __aar_dispatch('move', params, instance.m_char)
    return string.pack('<I4I4I4I4I4',
        (math.tointeger(params.movementType) or movement) & 0xffffffff,
        (math.tointeger(params.conversationId) or action) & 0xffffffff,
        (math.tointeger(params.roomTarget) or room) & 0xffffffff,
        activity_seat(params.target1) & 0xffffffff, activity_seat(params.target2) & 0xffffffff)
end
