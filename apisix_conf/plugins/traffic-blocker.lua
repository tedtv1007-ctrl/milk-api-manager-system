local core = require("apisix.core")
local plugin = require("apisix.plugin")

local schema = {
    type = "object",
    properties = {
        block_message = {type = "string", default = "Your IP is blocked by Milk APIM."},
    },
}

local metadata_schema = {
    type = "object",
    properties = {
        blacklist = {
            type = "array",
            items = {type = "string"}
        }
    }
}

local _M = {
    version = 0.2,
    priority = 10000,
    name = "traffic-blocker",
    schema = schema,
    metadata_schema = metadata_schema,
}

function _M.check_schema(conf)
    return core.schema.check(schema, conf)
end

-- The matcher is rebuilt only when the metadata changes, which replaces the list object.
local cached_list, cached_matcher

local function get_matcher(blacklist)
    if cached_list == blacklist then
        return cached_matcher
    end

    -- One bad entry would make the whole matcher fail and let everybody in, so drop it instead.
    local valid = {}
    for _, entry in ipairs(blacklist) do
        if core.ip.validate_cidr_or_ip(entry) then
            core.table.insert(valid, entry)
        else
            core.log.error("ignoring invalid blacklist entry: ", entry)
        end
    end

    cached_matcher = #valid > 0 and core.ip.create_ip_matcher(valid) or nil
    cached_list = blacklist
    return cached_matcher
end

function _M.access(conf, ctx)
    local ip = core.request.get_remote_client_ip(ctx)
    
    -- Fetch blacklist from plugin metadata (synced via Admin API)
    local metadata = plugin.plugin_metadata(_M.name)
    if not metadata or not metadata.value or not metadata.value.blacklist then
        return
    end

    local matcher = get_matcher(metadata.value.blacklist)
    if matcher and matcher:match(ip) then
        return 403, {message = conf.block_message}
    end
end

return _M
