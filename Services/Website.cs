using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Zapim.Marketing;

// Each brand can connect its own website, which Studio manages through the site's /api/studio/* routes.
// The connection is the brand's SocialAccount with Platform "Website": ExternalId is the site address, Name is the
// name the site reports, and ProtectedToken is the site's STUDIO_API_KEY, encrypted. Keys never reach browsers.
public record WebsiteConnection(string BaseUrl, string ApiKey);

public class WebsiteClient(IHttpClientFactory factory, IDataProtectionProvider protection, MarketingDb db)
{
    public const string Platform = "Website";
    private IDataProtector Protector => protection.CreateProtector("website-key-v1");

    public Task<SocialAccount?> Account(int brandId, CancellationToken ct = default) =>
        db.Accounts.SingleOrDefaultAsync(x => x.BrandId == brandId && x.Platform == Platform, ct);

    // Checks the address and key against the site, then saves them for the brand. A blank key keeps the current one.
    public async Task<SocialAccount> Connect(int brandId, string baseUrl, string apiKey, CancellationToken ct = default)
    {
        var url = NormalizeUrl(baseUrl);
        var account = await Account(brandId, ct);
        apiKey = apiKey.Trim();
        if (apiKey == "" && account is not null) apiKey = Protector.Unprotect(account.ProtectedToken);
        Rules.Require(apiKey.Length is >= 32 and <= 500, "Enter the website's Studio API key (STUDIO_API_KEY, at least 32 characters).");

        var ping = await Send(new WebsiteConnection(url, apiKey), HttpMethod.Get, "/ping", ct, null);
        if (account is null) { account = new SocialAccount { BrandId = brandId, Platform = Platform }; db.Accounts.Add(account); }
        account.ExternalId = url;
        account.Name = ping.TryGetProperty("site", out var site) && site.GetString() is { Length: > 0 } name ? name[..Math.Min(name.Length, 120)] : new Uri(url).Host;
        account.ProtectedToken = Protector.Protect(apiKey);
        account.ExpiresAt = new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        account.VerifiedAt = DateTime.UtcNow;
        return account;
    }

    public Task<JsonElement> Get(int brandId, string path, CancellationToken ct = default) => Call(brandId, HttpMethod.Get, path, null, ct);

    public async Task<JsonElement> Call(int brandId, HttpMethod method, string path, HttpContent? content, CancellationToken ct = default)
    {
        var account = await Account(brandId, ct) ?? throw new RuleException("This brand's website is not connected yet. An administrator can connect it under Accounts.", 409);
        return await Send(new WebsiteConnection(account.ExternalId, Protector.Unprotect(account.ProtectedToken)), method, path, ct, content);
    }

    // Copies the allowed text fields and an optional image from a browser form into a form for the website.
    public static async Task<MultipartFormDataContent> Form(HttpRequest request, string[] fields, string fileField, long maxBytes, string fileError)
    {
        var form = await request.ReadFormAsync();
        var content = new MultipartFormDataContent();
        foreach (var name in fields)
            if (form.TryGetValue(name, out var value)) content.Add(new StringContent(value.ToString()), name);
        if (form.Files.GetFile(fileField) is { Length: > 0 } file)
        {
            Rules.Require(file.Length <= maxBytes && file.ContentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif", fileError);
            var bytes = new MemoryStream(); await file.CopyToAsync(bytes); bytes.Position = 0;
            var part = new StreamContent(bytes); part.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType);
            content.Add(part, fileField, Path.GetFileName(file.FileName) is { Length: > 0 } n ? n : "image");
        }
        return content;
    }

    // https only, except for a website running on this computer during development.
    public static string NormalizeUrl(string value)
    {
        Rules.Require(Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http",
            "Enter the website address, for example https://zapim.com.");
        var local = uri!.IsLoopback || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || uri.Host == "host.docker.internal";
        Rules.Require(uri.Scheme == "https" || local, "Use an https:// address. Plain http is allowed only for a website on this computer.");
        Rules.Require(uri.Query == "" && uri.Fragment == "" && uri.UserInfo == "", "Enter only the website address, without ?, # or a user name.");
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private async Task<JsonElement> Send(WebsiteConnection c, HttpMethod method, string path, CancellationToken ct, HttpContent? content)
    {
        using var request = new HttpRequestMessage(method, $"{c.BaseUrl}/api/studio{path}") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage response;
        try { response = await factory.CreateClient("website").SendAsync(request, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new RuleException($"Could not reach the website at {c.BaseUrl}. Check the address and that the website is running.", 502);
        }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            Rules.Require(response.StatusCode != HttpStatusCode.Unauthorized, "The website rejected the API key. Check that it matches STUDIO_API_KEY on the website.", 502);
            Rules.Require(response.StatusCode != HttpStatusCode.ServiceUnavailable, "The website's Studio API is not set up yet. Add STUDIO_API_KEY to the website's settings.", 502);
            Rules.Require(response.StatusCode != HttpStatusCode.NotFound || path != "/ping", "This website does not have the Studio API yet. Add the Studio API files to the website first.", 502);
            // The site's own validation messages ("Add a cover image before publishing.") are passed on as they are.
            if (response.StatusCode is HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
                throw new RuleException(SiteError(body) ?? (response.StatusCode == HttpStatusCode.NotFound
                    ? "The website does not support this yet. Update the website's Studio API files." : "The website could not save this."),
                    response.StatusCode == HttpStatusCode.NotFound ? 404 : 400);
            Rules.Require(response.IsSuccessStatusCode, $"The website returned HTTP {(int)response.StatusCode}.", 502);
            try { return JsonDocument.Parse(body).RootElement.Clone(); }
            catch (JsonException) { throw new RuleException("The website did not answer with Studio API data. Check the address.", 502); }
        }
    }

    private static string? SiteError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var e) && e.GetString() is { Length: > 0 and <= 300 } m ? m : null;
        }
        catch (JsonException) { return null; }
    }
}
