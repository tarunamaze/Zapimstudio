using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Zapim.Marketing;

public record MetricoolBrand(string BlogId, string Label, string[] Networks);
public record MetricoolCredentials(string UserId, string Token);

// The one Metricool account used by all brands; otherwise read from server configuration (Metricool:UserId, Metricool:UserToken).
public record MetricoolSaved(string UserId, string ProtectedToken, DateTime UpdatedAt);
public class MetricoolSettings(IConfiguration config, Storage storage, IDataProtectionProvider protection)
    : SavedSettings<MetricoolSaved>(storage, protection, "metricool.json", "metricool-token-v1")
{
    public string Source => Load() is not null ? "app" : FromConfig() is not null ? "server" : "";
    public DateTime? UpdatedAt => Load()?.UpdatedAt;
    private MetricoolCredentials? FromConfig() =>
        config["Metricool:UserId"] is { Length: > 0 } id && config["Metricool:UserToken"] is { Length: > 0 } token ? new(id, token) : null;
    public MetricoolCredentials? Current => Load() is { } s ? new(s.UserId, Protector.Unprotect(s.ProtectedToken)) : FromConfig();
    public bool Configured => Current is not null;

    // A blank token keeps the token already in use.
    public void Save(string userId, string token)
    {
        Rules.Require(System.Text.RegularExpressions.Regex.IsMatch(userId, "^[0-9]{1,18}$"), "Enter the numeric Metricool user ID (the userId in the Metricool address bar).");
        token = token.Trim();
        if (token == "") token = Current?.Token ?? "";
        Rules.Require(token.Length is >= 10 and <= 4000, "Enter the Metricool API token from Metricool, Account settings, API.");
        Write(new MetricoolSaved(userId, Protector.Protect(token), DateTime.UtcNow));
    }
}

// Each Zapim brand maps to one Metricool brand (blogId), stored as the brand's SocialAccount with Platform "Metricool".
public class MetricoolClient(IHttpClientFactory factory, IConfiguration config, MetricoolSettings settings)
{
    public const string Platform = "Metricool";
    private string Api => (config["Metricool:BaseUrl"] is { Length: > 0 } url ? url : "https://app.metricool.com/api").TrimEnd('/');
    private static readonly Dictionary<string, string> Networks = new() { ["LinkedIn"] = "linkedin", ["Facebook"] = "facebook", ["Instagram"] = "instagram", ["Google"] = "gmb" };

    private HttpRequestMessage Request(HttpMethod method, string path, string blogId)
    {
        var account = settings.Current ?? throw new RuleException("Metricool is not set up. An administrator can add it under Settings.");
        var r = new HttpRequestMessage(method, $"{Api}{path}?blogId={Uri.EscapeDataString(blogId)}&userId={Uri.EscapeDataString(account.UserId)}");
        r.Headers.Add("X-Mc-Auth", account.Token);
        return r;
    }
    private async Task<JsonDocument> Json(HttpRequestMessage r, CancellationToken ct)
    {
        using (r)
        using (var response = await factory.CreateClient("external").SendAsync(r, ct))
        {
            Rules.Require((int)response.StatusCode is not (401 or 403), "Metricool rejected the API token. Check the user ID and API token under Settings, and that the Metricool plan includes API access.", 502);
            Rules.Require(response.IsSuccessStatusCode, $"Metricool returned HTTP {(int)response.StatusCode}. Check the brand in Metricool before retrying.", 502);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        }
    }

    // Lists the account's brands (authenticated with the requested blogId) and returns that brand with its connected networks.
    public async Task<MetricoolBrand> Brand(string blogId, CancellationToken ct = default)
    {
        using var profiles = await Json(Request(HttpMethod.Get, "/admin/simpleProfiles", blogId), ct);
        var brands = profiles.RootElement.ValueKind == JsonValueKind.Array ? profiles.RootElement : profiles.RootElement.GetProperty("data");
        foreach (var b in brands.EnumerateArray())
        {
            if (!b.TryGetProperty("id", out var id) || id.ToString() != blogId) continue;
            string Text(string name) => b.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var networks = new List<string>();
            if (Text("linkedinCompany") != "") networks.Add("LinkedIn");
            if (Text("facebookPageId") != "" || Text("facebook") != "") networks.Add("Facebook");
            if (Text("instagram") != "") networks.Add("Instagram");
            if (Text("gmb") != "") networks.Add("Google");
            var label = new[] { Text("label"), Text("title"), "Metricool brand " + blogId }.First(x => x != "");
            return new MetricoolBrand(blogId, label[..Math.Min(label.Length, 100)], [.. networks]);
        }
        throw new RuleException("This Metricool account has no brand with that ID.");
    }

    // Hands the post to Metricool's scheduler for immediate publication and returns Metricool's post ID.
    public async Task<string> Schedule(Post post, string caption, string blogId, string? mediaUrl, bool document, CancellationToken ct)
    {
        var network = Networks[post.Platform];
        // Metricool only accepts future publication times.
        var at = DateTime.UtcNow.AddMinutes(2).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        var body = new Dictionary<string, object>
        {
            ["publicationDate"] = new { dateTime = at, timezone = "UTC" },
            ["text"] = caption,
            ["providers"] = new[] { new { network } },
            ["media"] = mediaUrl is null ? Array.Empty<string>() : [mediaUrl],
            ["saveExternalMediaFiles"] = mediaUrl is not null,
            ["autoPublish"] = true,
            ["draft"] = false,
            ["shortener"] = false,
        };
        if (post.Platform == "Facebook") body["facebookData"] = new { type = "POST" };
        if (document) body["linkedinData"] = new { documentTitle = post.Title };
        if (post.Platform == "Instagram") body["instagramData"] = new { type = "POST", autoPublish = true };
        var request = Request(HttpMethod.Post, "/v2/scheduler/posts", blogId);
        request.Content = JsonContent.Create(body);
        using var result = await Json(request, ct);
        var data = result.RootElement.TryGetProperty("data", out var d) ? d : result.RootElement;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("id", out var postId)) throw new RuleException("Metricool returned no post ID. Check the Metricool planner before retrying.");
        return postId.ToString();
    }

    private static string S(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static JsonElement Data(JsonDocument d) => d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("data", out var x) ? x : d.RootElement;
    public static string NetworkName(string metricoolNetwork) => Networks.FirstOrDefault(n => n.Value == metricoolNetwork.ToLowerInvariant()).Key ?? metricoolNetwork;
    private static string Day(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    // A post in Metricool's planner, with each network's status (PUBLISHED, PENDING, ERROR...) and public link.
    public record ProviderState(string Network, string Status, string Url, string Detail);
    public async Task<ProviderState[]> Post(string blogId, string postId, CancellationToken ct)
    {
        Rules.Require(System.Text.RegularExpressions.Regex.IsMatch(postId, "^[0-9]{1,18}$"), "Unknown Metricool post.");
        using var doc = await Json(Request(HttpMethod.Get, $"/v2/scheduler/posts/{postId}", blogId), ct);
        var data = Data(doc);
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("providers", out var providers) || providers.ValueKind != JsonValueKind.Array) return [];
        return providers.EnumerateArray().Select(p => new ProviderState(NetworkName(S(p, "network")), S(p, "status").ToUpperInvariant(), S(p, "publicUrl"), S(p, "detailedStatus"))).ToArray();
    }

    // Published posts on every network of the brand in a period, with their metrics (likes, comments, impressions...).
    public record SummaryPost(string Network, string Text, string Link, string Picture, string Date, string Type, Dictionary<string, double> Metrics);
    public async Task<SummaryPost[]> Posts(string blogId, DateTime from, DateTime to, string timeZone, CancellationToken ct)
    {
        var r = Request(HttpMethod.Get, "/v2/analytics/brand-summary/posts", blogId);
        r.RequestUri = new Uri($"{r.RequestUri}&from={Day(from)}&to={Day(to)}&timezone={Uri.EscapeDataString(timeZone)}");
        using var doc = await Json(r, ct);
        var data = Data(doc);
        if (data.ValueKind != JsonValueKind.Array) return [];
        return data.EnumerateArray().Select(p =>
        {
            var metrics = new Dictionary<string, double>();
            if (p.TryGetProperty("metrics", out var m) && m.ValueKind == JsonValueKind.Object)
                foreach (var x in m.EnumerateObject()) if (x.Value.ValueKind == JsonValueKind.Number) metrics[x.Name] = x.Value.GetDouble();
            var date = p.TryGetProperty("publicationDate", out var d) ? S(d, "dateTime") : "";
            var network = S(p, "networkConnection") is { Length: > 0 } nc ? nc : S(p, "network");
            return new SummaryPost(NetworkName(network.Replace("_business", "")), S(p, "text"), S(p, "link"), S(p, "picture"), date, S(p, "type"), metrics);
        }).ToArray();
    }

    // One metric over a period: its values and Metricool's aggregate. Null when Metricool has no data for it.
    public record Point(string Date, double Value);
    public record Series(string Metric, double? Total, double? Last, Point[] Values);
    public async Task<Series?> Timeline(string blogId, string network, string metric, DateTime from, DateTime to, string timeZone, string subject, CancellationToken ct)
    {
        var r = Request(HttpMethod.Get, "/v2/analytics/timelines", blogId);
        r.RequestUri = new Uri($"{r.RequestUri}&network={network}&metric={metric}&from={Day(from)}&to={Day(to)}&timezone={Uri.EscapeDataString(timeZone)}{(subject.Length > 0 ? "&subject=" + subject : "")}");
        using var doc = await Json(r, ct);
        var data = Data(doc);
        var series = data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().FirstOrDefault() : data;
        if (series.ValueKind != JsonValueKind.Object || !series.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array) return null;
        var points = values.EnumerateArray().Where(v => v.TryGetProperty("value", out var n) && n.ValueKind == JsonValueKind.Number)
            .Select(v => new Point(S(v, "dateTime"), v.GetProperty("value").GetDouble())).OrderBy(v => v.Date).ToArray();
        double? total = series.TryGetProperty("aggregate", out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("value", out var av) && av.ValueKind == JsonValueKind.Number ? av.GetDouble() : null;
        return new Series(metric, total, points.Length > 0 ? points[^1].Value : null, points);
    }

    // Metricool's best hours to post on a network (0-6 = Monday-Sunday as Metricool numbers them), highest value first.
    public async Task<(int Day, int Hour, int Value)[]> BestTimes(string blogId, string network, DateTime from, DateTime to, string timeZone, CancellationToken ct)
    {
        var r = Request(HttpMethod.Get, $"/v2/scheduler/besttimes/{network}", blogId);
        r.RequestUri = new Uri($"{r.RequestUri}&start={Day(from)}&end={Day(to)}&timezone={Uri.EscapeDataString(timeZone)}");
        using var doc = await Json(r, ct);
        var data = Data(doc);
        if (data.ValueKind != JsonValueKind.Array) return [];
        return data.EnumerateArray().Where(d => d.TryGetProperty("dayOfWeek", out _) && d.TryGetProperty("bestTimesByHour", out var h) && h.ValueKind == JsonValueKind.Array)
            .SelectMany(d => d.GetProperty("bestTimesByHour").EnumerateArray().Select(h => (d.GetProperty("dayOfWeek").GetInt32(), h.GetProperty("hourOfDay").GetInt32(), h.GetProperty("value").GetInt32())))
            .OrderByDescending(x => x.Item3).ToArray();
    }
    public static string Network(string platform) => Networks[platform];
}
