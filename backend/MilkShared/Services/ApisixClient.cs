using MilkApiManager.Models.Apisix;
using MilkApiManager.Options;
using ApisixRoute = MilkApiManager.Models.Apisix.Route;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace MilkApiManager.Services
{
    public class ApisixClient : IApisixClient
    {
        private const string TrafficBlocker = "traffic-blocker";
        private const string BlacklistRuleId = "milk-traffic-blocker";
        private const string IpRestriction = "ip-restriction";
        private const string KeyAuth = "key-auth";

        private readonly HttpClient _httpClient;
        private readonly ILogger<ApisixClient> _logger;
        private readonly string _adminKey;
        private readonly JsonSerializerOptions _jsonSerializerOptions;

        public ApisixClient(HttpClient httpClient, ILogger<ApisixClient> logger, IOptions<ApisixOptions> options)
        {
            _httpClient = httpClient;
            _logger = logger;
            _httpClient.BaseAddress = new Uri(options.Value.AdminUrl);
            _adminKey = options.Value.AdminKey;
            
            _jsonSerializerOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            };
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, string path, object? body = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-API-KEY", _adminKey);
            if (body != null)
            {
                var json = JsonSerializer.Serialize(body, _jsonSerializerOptions);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            return request;
        }

        public virtual async Task CreateRouteAsync(string id, ApisixRoute routeConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"routes/{id}", routeConfig);
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to create route {RouteId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created route {RouteId}", id);
        }

        public virtual async Task DeleteRouteAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Delete, $"routes/{id}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete route {RouteId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted route {RouteId}", id);
        }
        
        public virtual async Task<string> GetRoutesAsync()
        {
             var request = CreateRequest(HttpMethod.Get, "routes");
             var response = await _httpClient.SendAsync(request);
             return await response.Content.ReadAsStringAsync();
        }

        private string ExtractValueFromJson(string json)
        {
            var root = JsonSerializer.Deserialize<JsonElement>(json);
            if (root.TryGetProperty("value", out var v)) return v.GetRawText();
            if (root.TryGetProperty("node", out var n) && n.TryGetProperty("value", out var nv)) return nv.GetRawText();
            return root.GetRawText();
        }

        public virtual async Task<ApisixRoute?> GetRouteAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Get, $"routes/{id}");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var valueStr = ExtractValueFromJson(json);
            return JsonSerializer.Deserialize<ApisixRoute>(valueStr, _jsonSerializerOptions);
        }

        public virtual async Task UpdateRouteAsync(string id, ApisixRoute routeConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"routes/{id}", routeConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully updated route {RouteId}", id);
        }

        public virtual async Task CreateServiceAsync(string id, Service serviceConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"services/{id}", serviceConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created service {ServiceId}", id);
        }

        public virtual async Task<Service?> GetServiceAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Get, $"services/{id}");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var valueStr = ExtractValueFromJson(json);
            return JsonSerializer.Deserialize<Service>(valueStr, _jsonSerializerOptions);
        }

        public virtual async Task<string> GetServicesAsync()
        {
            var request = CreateRequest(HttpMethod.Get, "services");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public virtual async Task UpdateServiceAsync(string id, Service serviceConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"services/{id}", serviceConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully updated service {ServiceId}", id);
        }

        public virtual async Task DeleteServiceAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Delete, $"services/{id}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete service {ServiceId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted service {ServiceId}", id);
        }

        public virtual async Task CreateConsumerAsync(string username, Consumer consumerConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"consumers/{username}", consumerConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created consumer {Username}", username);
        }

        public virtual async Task<Consumer?> GetConsumerAsync(string username)
        {
            var request = CreateRequest(HttpMethod.Get, $"consumers/{username}");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var valueStr = ExtractValueFromJson(json);
            return JsonSerializer.Deserialize<Consumer>(valueStr, _jsonSerializerOptions);
        }

        public virtual async Task<string> GetConsumersAsync()
        {
            var request = CreateRequest(HttpMethod.Get, "consumers");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public virtual async Task UpdateConsumerAsync(string username, object consumerConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"consumers/{username}", consumerConfig);
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to update consumer {Username}. APISIX returned {StatusCode}: {ErrorResponse}", username, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully updated consumer {Username}", username);
        }

        public virtual async Task DeleteConsumerAsync(string username)
        {
            var request = CreateRequest(HttpMethod.Delete, $"consumers/{username}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete consumer {Username}. APISIX returned {StatusCode}: {ErrorResponse}", username, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted consumer {Username}", username);
        }

        public virtual async Task<List<Route>> GetRoutesTypedAsync()
        {
            var json = await GetRoutesAsync();
            return ParseApisixList<Route>(json);
        }

        public virtual async Task<List<Service>> GetServicesTypedAsync()
        {
            var json = await GetServicesAsync();
            return ParseApisixList<Service>(json);
        }

        public virtual async Task<List<Consumer>> GetConsumersTypedAsync()
        {
            var json = await GetConsumersAsync();
            return ParseApisixList<Consumer>(json);
        }

        public virtual async Task<List<ConsumerGroup>> GetConsumerGroupsTypedAsync()
        {
            var json = await GetConsumerGroupsAsync();
            return ParseApisixList<ConsumerGroup>(json);
        }

        private List<T> ParseApisixList<T>(string json)
        {
            var doc = JsonDocument.Parse(json);
            var items = new List<T>();

            // APISIX v3 format: { "list": [ { "value": {...} } ] }
            if (doc.RootElement.TryGetProperty("list", out var list))
            {
                foreach (var item in list.EnumerateArray())
                {
                    if (item.TryGetProperty("value", out var val))
                    {
                        var parsed = JsonSerializer.Deserialize<T>(val.GetRawText(), _jsonSerializerOptions);
                        if (parsed != null) items.Add(parsed);
                    }
                }
            }
            // APISIX v2 format: { "node": { "nodes": [ { "value": {...} } ] } }
            else if (doc.RootElement.TryGetProperty("node", out var node) && node.TryGetProperty("nodes", out var nodes))
            {
                foreach (var item in nodes.EnumerateArray())
                {
                    if (item.TryGetProperty("value", out var val))
                    {
                        var parsed = JsonSerializer.Deserialize<T>(val.GetRawText(), _jsonSerializerOptions);
                        if (parsed != null) items.Add(parsed);
                    }
                }
            }

            return items;
        }

        public virtual async Task<List<string>> GetBlacklistAsync()
        {
            // APISIX 3.11 crashes with a 500 when asked for metadata that was never set, which is the
            // state of a fresh installation. Listing works, and keeps a real failure distinguishable.
            using var doc = JsonDocument.Parse(await SendCheckedAsync(HttpMethod.Get, "plugin_metadata"));

            if (doc.RootElement.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in list.EnumerateArray())
                {
                    if (item.GetProperty("key").GetString()?.EndsWith($"/{TrafficBlocker}") == true &&
                        item.GetProperty("value").TryGetProperty("blacklist", out var blacklist))
                    {
                        return blacklist.Deserialize<List<string>>() ?? new List<string>();
                    }
                }
            }

            return new List<string>();
        }

        public virtual async Task UpdateBlacklistAsync(List<string> blacklist)
        {
            var body = new { blacklist = blacklist };
            var request = CreateRequest(HttpMethod.Put, "plugin_metadata/traffic-blocker", body);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            await EnsureBlacklistIsEnforcedAsync();
            _logger.LogInformation("Successfully updated traffic-blocker blacklist");
        }

        /// <summary>
        /// The metadata only holds the list; APISIX runs a plugin only where it is bound. A global rule
        /// makes the blacklist apply to every route.
        /// </summary>
        private async Task EnsureBlacklistIsEnforcedAsync()
        {
            var rules = await GetGlobalRulesTypedAsync();
            if (rules.Any(r => r.Plugins?.ContainsKey(TrafficBlocker) == true)) return;

            await CreateGlobalRuleAsync(BlacklistRuleId, new GlobalRule
            {
                Plugins = new Dictionary<string, object> { [TrafficBlocker] = new { } }
            });
        }

        public virtual async Task UpdateGlobalPlugin(string pluginName, object body)
        {
            var request = CreateRequest(HttpMethod.Put, $"plugin_metadata/{pluginName}", body);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully updated plugin metadata: {PluginName}", pluginName);
        }

        // ========================
        // Targeted updates (PATCH): change one attribute, leave the rest untouched.
        // Reading a route into the DTO and writing it back would drop every field the DTO does not model.
        // ========================

        public virtual async Task<JsonElement?> GetRoutePluginAsync(string routeId, string pluginName) =>
            await GetAttributeAsync($"routes/{Uri.EscapeDataString(routeId)}", "plugins", pluginName);

        public virtual async Task SetRoutePluginAsync(string routeId, string pluginName, object config)
        {
            await SendCheckedAsync(HttpMethod.Patch, $"routes/{Uri.EscapeDataString(routeId)}/plugins/{pluginName}", config);
            _logger.LogInformation("Set plugin {PluginName} on route {RouteId}", pluginName, routeId);
        }

        public virtual async Task RemoveRoutePluginAsync(string routeId, string pluginName)
        {
            try
            {
                // APISIX rejects a null for a plugin that is not there.
                if (await GetRoutePluginAsync(routeId, pluginName) == null) return;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return; // The route is gone, and the plugin with it.
            }

            await SendCheckedAsync(HttpMethod.Patch, $"routes/{Uri.EscapeDataString(routeId)}",
                new Dictionary<string, object> { ["plugins"] = new Dictionary<string, object?> { [pluginName] = null } });
            _logger.LogInformation("Removed plugin {PluginName} from route {RouteId}", pluginName, routeId);
        }

        public virtual async Task SetRouteUpstreamAsync(string routeId, string upstreamId)
        {
            var path = $"routes/{Uri.EscapeDataString(routeId)}";
            var body = new Dictionary<string, object?> { ["upstream_id"] = upstreamId };
            if (await GetAttributeAsync(path, "upstream") != null) body["upstream"] = null;

            await SendCheckedAsync(HttpMethod.Patch, path, body);
            _logger.LogInformation("Pointed route {RouteId} at upstream {UpstreamId}", routeId, upstreamId);
        }

        public virtual async Task<bool> UpstreamExistsAsync(string upstreamId)
        {
            try
            {
                await SendCheckedAsync(HttpMethod.Get, $"upstreams/{Uri.EscapeDataString(upstreamId)}");
                return true;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return false;
            }
        }

        public virtual async Task<JsonElement?> GetUpstreamChecksAsync(string upstreamId) =>
            await GetAttributeAsync($"upstreams/{Uri.EscapeDataString(upstreamId)}", "checks");

        public virtual async Task SetUpstreamChecksAsync(string upstreamId, object? checks)
        {
            var path = $"upstreams/{Uri.EscapeDataString(upstreamId)}";
            if (checks != null)
            {
                await SendCheckedAsync(HttpMethod.Patch, $"{path}/checks", checks);
            }
            else
            {
                try
                {
                    if (await GetUpstreamChecksAsync(upstreamId) == null) return;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return;
                }
                await SendCheckedAsync(HttpMethod.Patch, path, new Dictionary<string, object?> { ["checks"] = null });
            }
            _logger.LogInformation("Updated health checks of upstream {UpstreamId}", upstreamId);
        }

        public virtual async Task<string?> GetConsumerKeyAsync(string username) =>
            (await GetConsumerNodeAsync(username))?["plugins"]?[KeyAuth]?["key"]?.GetValue<string>();

        public virtual async Task RemoveConsumerKeyAsync(string username)
        {
            // Consumers do not support PATCH. Edit the raw document so unmodelled fields survive.
            var consumer = await GetConsumerNodeAsync(username);
            if (consumer?["plugins"] is not JsonObject plugins || !plugins.Remove(KeyAuth)) return;

            // APISIX returns these but rejects them in a PUT.
            consumer.Remove("create_time");
            consumer.Remove("update_time");

            await SendCheckedAsync(HttpMethod.Put, $"consumers/{Uri.EscapeDataString(username)}", consumer);
            _logger.LogInformation("Removed the API key of consumer {Username}", username);
        }

        private async Task<JsonObject?> GetConsumerNodeAsync(string username)
        {
            try
            {
                var json = await SendCheckedAsync(HttpMethod.Get, $"consumers/{Uri.EscapeDataString(username)}");
                return JsonNode.Parse(ExtractValueFromJson(json)) as JsonObject;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }
        }

        private async Task<JsonElement?> GetAttributeAsync(string path, params string[] keys)
        {
            using var doc = JsonDocument.Parse(ExtractValueFromJson(await SendCheckedAsync(HttpMethod.Get, path)));
            var current = doc.RootElement;
            foreach (var key in keys)
            {
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(key, out current)) return null;
            }
            return current.Clone();
        }

        /// <summary>Sends a request and, on failure, throws with the reason APISIX gave.</summary>
        private async Task<string> SendCheckedAsync(HttpMethod method, string path, object? body = null)
        {
            using var response = await SendAsync(CreateRequest(method, path, body));
            var content = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"APISIX {method} {path} returned {(int)response.StatusCode}: {content.Trim()}", null, response.StatusCode);
            }
            return content;
        }

        /// <summary>
        /// The resilience handler reports timeouts and an open circuit with Polly exceptions. To callers
        /// they are the same thing as an unreachable gateway.
        /// </summary>
        private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            try
            {
                return await _httpClient.SendAsync(request);
            }
            catch (Polly.ExecutionRejectedException ex)
            {
                throw new HttpRequestException($"APISIX did not answer {request.Method} {request.RequestUri}: {ex.Message}", ex);
            }
        }

        // Per-route whitelist, held in the route's ip-restriction plugin
        public virtual async Task<List<string>> GetWhitelistForRouteAsync(string routeId)
        {
            try
            {
                return await GetRoutePluginAsync(routeId, IpRestriction) is { } plugin && plugin.TryGetProperty("whitelist", out var list)
                    ? list.Deserialize<List<string>>() ?? new List<string>()
                    : new List<string>();
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return new List<string>();
            }
        }

        public virtual async Task UpdateWhitelistForRouteAsync(string routeId, List<string> whitelist)
        {
            if (whitelist.Count > 0)
            {
                await SetRoutePluginAsync(routeId, IpRestriction, new { whitelist });
            }
            else if ((await GetWhitelistForRouteAsync(routeId)).Count > 0)
            {
                await RemoveRoutePluginAsync(routeId, IpRestriction);
            }
        }

        public virtual async Task CreateConsumerGroupAsync(string id, ConsumerGroup groupConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"consumer_groups/{id}", groupConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created consumer group {GroupId}", id);
        }

        public virtual async Task<string> GetConsumerGroupsAsync()
        {
            var request = CreateRequest(HttpMethod.Get, "consumer_groups");
            var response = await _httpClient.SendAsync(request);
            // APISIX might return 404 if no groups exist or feature disabled, handle gracefully?
            // Usually returns empty list.
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public virtual async Task DeleteConsumerGroupAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Delete, $"consumer_groups/{id}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete consumer group {GroupId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted consumer group {GroupId}", id);
        }

        // ========================
        // Upstream CRUD
        // ========================

        public virtual async Task CreateUpstreamAsync(string id, StandaloneUpstream upstreamConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"upstreams/{id}", upstreamConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created upstream {UpstreamId}", id);
        }

        public virtual async Task<StandaloneUpstream?> GetUpstreamAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Get, $"upstreams/{id}");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var valueStr = ExtractValueFromJson(json);
            return JsonSerializer.Deserialize<StandaloneUpstream>(valueStr, _jsonSerializerOptions);
        }

        public virtual async Task<string> GetUpstreamsAsync()
        {
            var request = CreateRequest(HttpMethod.Get, "upstreams");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public virtual async Task<List<StandaloneUpstream>> GetUpstreamsTypedAsync()
        {
            var json = await GetUpstreamsAsync();
            return ParseApisixList<StandaloneUpstream>(json);
        }

        public virtual async Task UpdateUpstreamAsync(string id, StandaloneUpstream upstreamConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"upstreams/{id}", upstreamConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully updated upstream {UpstreamId}", id);
        }

        public virtual async Task DeleteUpstreamAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Delete, $"upstreams/{id}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete upstream {UpstreamId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted upstream {UpstreamId}", id);
        }

        // ========================
        // SSL Certificate CRUD
        // ========================

        public virtual async Task CreateSslAsync(string id, SslCertificate sslConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"ssls/{id}", sslConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created SSL certificate {SslId}", id);
        }

        public virtual async Task<SslCertificate?> GetSslAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Get, $"ssls/{id}");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var valueStr = ExtractValueFromJson(json);
            return JsonSerializer.Deserialize<SslCertificate>(valueStr, _jsonSerializerOptions);
        }

        public virtual async Task<string> GetSslsAsync()
        {
            var request = CreateRequest(HttpMethod.Get, "ssls");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public virtual async Task<List<SslCertificate>> GetSslsTypedAsync()
        {
            var json = await GetSslsAsync();
            return ParseApisixList<SslCertificate>(json);
        }

        public virtual async Task UpdateSslAsync(string id, SslCertificate sslConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"ssls/{id}", sslConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully updated SSL certificate {SslId}", id);
        }

        public virtual async Task DeleteSslAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Delete, $"ssls/{id}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete SSL certificate {SslId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted SSL certificate {SslId}", id);
        }

        // ========================
        // Global Rules CRUD
        // ========================

        public virtual async Task CreateGlobalRuleAsync(string id, GlobalRule ruleConfig)
        {
            var request = CreateRequest(HttpMethod.Put, $"global_rules/{id}", ruleConfig);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created global rule {RuleId}", id);
        }

        public virtual async Task<string> GetGlobalRulesAsync()
        {
            var request = CreateRequest(HttpMethod.Get, "global_rules");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public virtual async Task<List<GlobalRule>> GetGlobalRulesTypedAsync()
        {
            var json = await GetGlobalRulesAsync();
            return ParseApisixList<GlobalRule>(json);
        }

        public virtual async Task DeleteGlobalRuleAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Delete, $"global_rules/{id}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete global rule {RuleId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted global rule {RuleId}", id);
        }

        // ========================
        // Plugin Configs CRUD
        // ========================

        public virtual async Task CreatePluginConfigAsync(string id, PluginConfig configData)
        {
            var request = CreateRequest(HttpMethod.Put, $"plugin_configs/{id}", configData);
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully created plugin config {ConfigId}", id);
        }

        public virtual async Task<string> GetPluginConfigsAsync()
        {
            var request = CreateRequest(HttpMethod.Get, "plugin_configs");
            var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        public virtual async Task<List<PluginConfig>> GetPluginConfigsTypedAsync()
        {
            var json = await GetPluginConfigsAsync();
            return ParseApisixList<PluginConfig>(json);
        }

        public virtual async Task DeletePluginConfigAsync(string id)
        {
            var request = CreateRequest(HttpMethod.Delete, $"plugin_configs/{id}");
            var response = await _httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Failed to delete plugin config {ConfigId}. APISIX returned {StatusCode}: {ErrorResponse}", id, response.StatusCode, errorContent);
            }
            response.EnsureSuccessStatusCode();
            _logger.LogInformation("Successfully deleted plugin config {ConfigId}", id);
        }

        // ========================
        // Server Info
        // ========================

        public virtual async Task<string> GetServerInfoAsync()
        {
            try
            {
                var request = CreateRequest(HttpMethod.Get, "server_info");
                var response = await _httpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to get APISIX server info");
                return "{}";
            }
        }
    }
}
