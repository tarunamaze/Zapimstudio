using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Zapim.Marketing;

// Autopilot: Studio writes posts with premium creatives into the brand's posting slots and sends them for approval.
// Approving an Autopilot post books it into its slot; it then goes to every chosen network at that time.
public record AutopilotConfig
{
    public int[] BrandIds { get; init; } = [];
    public bool Paused { get; init; } = true;
    public int AheadDays { get; init; } = 7;
    public string WriteAt { get; init; } = "08:00";
    public string[] Themes { get; init; } = ["Voice AI agents", "WhatsApp Business API", "RCS messaging", "Bulk SMS and OTP", "Customer success stories", "Tips and how-tos", "Festivals and special days"];
    public int NoRepeatDays { get; init; } = 7;
    public string[] Times { get; init; } = ["10:00", "17:00"];
    public string[] Days { get; init; } = ["Mon", "Tue", "Wed", "Thu", "Fri"];
    public string TimeZone { get; init; } = "Asia/Kolkata";
    public string[] SkipDates { get; init; } = [];
    public string ImageStyle { get; init; } = "art";
    // What the pictures show: "mix" (people photos and graphic designs in turn), "people" or "graphic".
    public string VisualMix { get; init; } = "mix";
    public bool Logo { get; init; } = true;
    public decimal MonthlyBudget { get; init; } = 30;
    public string LookNotes { get; init; } = "";
    // Design styles (Design styles page) Autopilot draws images in; several for one brand are taken in turn. None: ImageStyle.
    public string[] DesignStyleIds { get; init; } = [];
    public int Hashtags { get; init; } = 5;
    public string FixedTags { get; init; } = "";
    public string Language { get; init; } = "English";
    public string ToneNotes { get; init; } = "";
    public string NetworkMode { get; init; } = "all";
    public string[] Networks { get; init; } = ["LinkedIn", "Instagram", "Facebook"];
    public DateTime? UpdatedAt { get; init; }
}

public class AutopilotSettings(Storage storage, IDataProtectionProvider protection) : SavedSettings<AutopilotConfig>(storage, protection, "autopilot.json", "autopilot-v1")
{
    public static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    public static readonly string[] Zones = ["Asia/Kolkata", "Asia/Dubai", "Europe/London", "America/New_York", "UTC"];
    public static readonly string[] Styles = ["art", "photo", "ai"];
    public bool Saved => Load() is not null;
    public AutopilotConfig Current => Load() ?? new AutopilotConfig();

    public AutopilotConfig Save(AutopilotConfig c, int[] knownBrands)
    {
        static string[] Clean(string[] items, int max, int length) => items.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().Take(max).Select(x => x[..Math.Min(x.Length, length)]).ToArray();
        var times = Clean(c.Times, 8, 5);
        Rules.Require(times.Length > 0 && times.All(t => Regex.IsMatch(t, "^([01][0-9]|2[0-3]):[0-5][0-9]$")), "Enter posting times as HH:mm, for example 10:00, 17:00.");
        Rules.Require(c.Days.Length > 0 && c.Days.All(DayNames.Contains), "Choose at least one day to post on.");
        Rules.Require(Zones.Contains(c.TimeZone), "Choose a listed time zone.");
        Rules.Require(c.AheadDays is >= 1 and <= 30 && c.NoRepeatDays is >= 0 and <= 60, "Keep posts ready 1 to 30 days ahead.");
        Rules.Require(Regex.IsMatch(c.WriteAt, "^([01][0-9]|2[0-3]):[0-5][0-9]$"), "Enter the daily writing time as HH:mm.");
        var themes = Clean(c.Themes, 40, 120);
        Rules.Require(themes.Length > 0, "Add at least one topic.");
        var skip = Clean(c.SkipDates, 120, 10);
        Rules.Require(skip.All(d => DateOnly.TryParseExact(d, "yyyy-MM-dd", out _)), "Enter dates to skip as yyyy-MM-dd, one per line.");
        Rules.Require(Styles.Contains(c.ImageStyle), "Choose an image style.");
        Rules.Require(ContentService.VisualMixes.Contains(c.VisualMix ?? "mix"), "Choose what the pictures show.");
        Rules.Require(c.MonthlyBudget is >= 0 and <= 1000, "Set a monthly image budget between 0 and 1,000 USD.");
        Rules.Require(c.Hashtags is >= 0 and <= 15, "Use 0 to 15 hashtags.");
        Rules.Require(c.LookNotes.Length <= 1000 && c.ToneNotes.Length <= 1000 && c.FixedTags.Length <= 200 && c.Language.Trim().Length is > 0 and <= 40, "Keep notes under 1,000 characters.");
        Rules.Require(c.NetworkMode is "all" or "chosen", "Choose where posts go.");
        var networks = ContentService.Platforms.Where(c.Networks.Contains).ToArray();
        Rules.Require(c.NetworkMode == "all" || networks.Length > 0, "Choose at least one network.");
        Rules.Require(c.BrandIds.All(knownBrands.Contains), "Unknown brand.");
        var saved = c with { VisualMix = c.VisualMix ?? "mix", Times = times.OrderBy(t => t).ToArray(), Themes = themes, SkipDates = skip, Networks = networks, BrandIds = c.BrandIds.Distinct().ToArray(), DesignStyleIds = c.DesignStyleIds.Distinct().Take(60).ToArray(), Language = c.Language.Trim(), UpdatedAt = DateTime.UtcNow };
        Write(saved);
        return saved;
    }

    public static TimeZoneInfo Zone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Windows without ICU only knows Windows zone names.
            var windows = new Dictionary<string, string> { ["Asia/Kolkata"] = "India Standard Time", ["Asia/Dubai"] = "Arabian Standard Time", ["Europe/London"] = "GMT Standard Time", ["America/New_York"] = "Eastern Standard Time" };
            try { return windows.TryGetValue(id, out var w) ? TimeZoneInfo.FindSystemTimeZoneById(w) : TimeZoneInfo.Utc; } catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
        }
    }

    // Every posting slot (UTC) between two moments, from the days, times, skip dates and time zone.
    public static List<DateTime> Slots(AutopilotConfig c, DateTime fromUtc, DateTime toUtc)
    {
        var zone = Zone(c.TimeZone);
        var slots = new List<DateTime>();
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(fromUtc, zone));
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(toUtc, zone));
        for (; day <= last; day = day.AddDays(1))
        {
            if (!c.Days.Contains(DayNames[((int)day.DayOfWeek + 6) % 7]) || c.SkipDates.Contains(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))) continue;
            foreach (var t in c.Times)
            {
                var local = day.ToDateTime(TimeOnly.ParseExact(t, "HH:mm", CultureInfo.InvariantCulture));
                if (zone.IsInvalidTime(local)) continue;
                var utc = TimeZoneInfo.ConvertTimeToUtc(local, zone);
                if (utc >= fromUtc && utc <= toUtc) slots.Add(utc);
            }
        }
        return slots;
    }
}

public record AutopilotPostMeta(string Topic, string Kicker, string Direction, DateTime CreatedAt, string StyleId = "");
public class AutopilotStateData
{
    public Dictionary<int, string> LastRun { get; set; } = [];
    public Dictionary<string, decimal> Spend { get; set; } = [];
    public Dictionary<int, Dictionary<string, string>> Topics { get; set; } = [];
    // Topics in the order Autopilot picked them per brand (newest last), so the rotation is a true round robin.
    public Dictionary<int, List<string>> TopicOrder { get; set; } = [];
    public Dictionary<int, AutopilotPostMeta> Posts { get; set; } = [];
    public List<int> Requested { get; set; } = [];
    public string Message { get; set; } = "";
    public DateTime? MessageAt { get; set; }
    public DateTime? LastLiveCheck { get; set; }
}

// Autopilot's working state (last runs, monthly image spend, topics used, run requests), in the storage folder.
public class AutopilotState(Storage storage)
{
    private readonly Lock gate = new();
    private AutopilotStateData? data;
    private string FilePath => Path.Combine(storage.Root, "autopilot-state.json");
    public static string Month(DateTime utc) => utc.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public AutopilotStateData Read()
    {
        lock (gate)
        {
            data ??= File.Exists(FilePath) ? JsonSerializer.Deserialize<AutopilotStateData>(File.ReadAllText(FilePath)) ?? new() : new();
            return JsonSerializer.Deserialize<AutopilotStateData>(JsonSerializer.Serialize(data))!;
        }
    }
    public void Update(Action<AutopilotStateData> change)
    {
        lock (gate)
        {
            data ??= File.Exists(FilePath) ? JsonSerializer.Deserialize<AutopilotStateData>(File.ReadAllText(FilePath)) ?? new() : new();
            change(data);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(data));
        }
    }
    public decimal SpentThisMonth => Read().Spend.GetValueOrDefault(Month(DateTime.UtcNow));
    public void AddSpend(decimal amount) => Update(s => s.Spend[Month(DateTime.UtcNow)] = s.Spend.GetValueOrDefault(Month(DateTime.UtcNow)) + amount);
    public void Note(string message) => Update(s => { s.Message = message.Length > 400 ? message[..400] : message; s.MessageAt = DateTime.UtcNow; });
}

public class AutopilotService(MarketingDb db, AutopilotSettings settings, AutopilotState state, ContentService content, MetricoolClient metricool, MetricoolSettings metricoolSettings, IConfiguration config, DesignStyles styles)
{
    // The brand's next design style from those chosen for Autopilot: the one used least in recent Autopilot posts.
    public DesignStyle? NextStyle(int brandId, AutopilotConfig c)
    {
        var chosen = c.DesignStyleIds.Select(styles.Find).OfType<DesignStyle>().Where(s => s.BrandId == brandId).ToList();
        if (chosen.Count == 0) return null;
        var used = state.Read().Posts.Values.GroupBy(m => m.StyleId).ToDictionary(g => g.Key, g => g.Count());
        return chosen.OrderBy(s => used.GetValueOrDefault(s.Id)).ThenBy(s => Array.IndexOf(c.DesignStyleIds, s.Id)).First();
    }
    public const int MaxPerRun = 14;

    // The networks a brand's Autopilot posts go to: all networks connected in Metricool, or the chosen ones that are connected.
    public async Task<string[]> Networks(int brandId, AutopilotConfig c, CancellationToken ct)
    {
        string[] connected;
        var mapped = metricoolSettings.Configured ? await db.Accounts.SingleOrDefaultAsync(x => x.BrandId == brandId && x.Platform == MetricoolClient.Platform, ct) : null;
        if (mapped is not null) connected = (await metricool.Brand(mapped.ExternalId, ct)).Networks;
        else connected = await db.Accounts.Where(x => x.BrandId == brandId && x.VerifiedAt != null).Select(x => x.Platform).ToArrayAsync(ct);
        return ContentService.Platforms.Where(p => connected.Contains(p) && (c.NetworkMode == "all" || c.Networks.Contains(p))).ToArray();
    }

    private async Task<HashSet<DateTime>> Taken(int brandId, int exceptPostId, CancellationToken ct) =>
        (await db.Posts.Where(p => p.BrandId == brandId && p.Id != exceptPostId && p.Status != "Archived" && p.ScheduledAt != null).Select(p => p.ScheduledAt!.Value).ToListAsync(ct))
        .Select(t => new DateTime(t.Ticks - t.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc)).ToHashSet();

    // Another post of the brand that is booked (scheduled, sending or sent) for the same minute: one post per brand per minute.
    public static async Task<Post?> Clash(MarketingDb db, int brandId, int exceptPostId, DateTime when, CancellationToken ct = default)
    {
        var from = new DateTime(when.Ticks - when.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc); var to = from.AddMinutes(1);
        return await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.BrandId == brandId && p.Id != exceptPostId && (p.Status == "Scheduled" || p.Status == "Publishing" || p.Status == "Published")
            && p.ScheduledAt >= from && p.ScheduledAt < to, ct);
    }
    // True when no other non-archived post of the brand holds that minute (booked, or suggested to an Autopilot draft).
    public async Task<bool> IsFree(int brandId, int exceptPostId, DateTime when, CancellationToken ct) =>
        !(await Taken(brandId, exceptPostId, ct)).Contains(new DateTime(when.Ticks - when.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc));

    public async Task<DateTime?> NextFreeSlot(int brandId, int exceptPostId, CancellationToken ct)
    {
        var c = settings.Current; var taken = await Taken(brandId, exceptPostId, ct);
        return AutopilotSettings.Slots(c, DateTime.UtcNow.AddMinutes(5), DateTime.UtcNow.AddDays(60)).FirstOrDefault(s => !taken.Contains(s)) is var s && s != default ? s : null;
    }

    // The topic for one slot: never one used within NoRepeatDays of the slot (before or after it: slots are filled ahead),
    // and among the rest the one picked longest ago, so every topic gets its turn. When every topic is that close, it still
    // takes the one picked longest ago instead of comparing dates, which repeated a newly added topic in every slot.
    private static string Topic(AutopilotConfig c, Dictionary<string, string> used, List<string> order, DateOnly day)
    {
        bool Near(string t) => used.TryGetValue(t, out var d) && DateOnly.TryParseExact(d, "yyyy-MM-dd", out var x) && Math.Abs(day.DayNumber - x.DayNumber) < c.NoRepeatDays;
        int Since(string t) { var i = order.LastIndexOf(t); return i < 0 ? int.MaxValue : order.Count - 1 - i; }
        var pool = c.Themes.Where(t => !Near(t)).ToArray();
        return (pool.Length > 0 ? pool : c.Themes).OrderByDescending(Since).ThenBy(t => Array.IndexOf(c.Themes, t)).First();
    }

    // Fills the brand's free slots in the next AheadDays with posts awaiting approval. Returns how many were created.
    public async Task<int> Fill(int brandId, CancellationToken ct)
    {
        var c = settings.Current;
        var brand = await db.Brands.FindAsync([brandId], ct) ?? throw new RuleException("Brand not found.");
        var networks = await Networks(brandId, c, ct);
        Rules.Require(networks.Length > 0, $"{brand.Name}: no connected network to post to. Map the brand to Metricool under Accounts.");
        var taken = await Taken(brandId, 0, ct);
        var free = AutopilotSettings.Slots(c, DateTime.UtcNow.AddMinutes(60), DateTime.UtcNow.AddDays(c.AheadDays)).Where(s => !taken.Contains(s)).Take(MaxPerRun).ToList();
        var zone = AutopilotSettings.Zone(c.TimeZone);
        var created = 0;
        foreach (var slot in free)
        {
            Rules.Require(state.SpentThisMonth + ContentService.PremiumImageCost <= c.MonthlyBudget, $"Monthly image budget of {c.MonthlyBudget:0.##} USD reached; Autopilot stopped creating posts until next month or a higher budget.");
            var local = TimeZoneInfo.ConvertTimeFromUtc(slot, zone);
            var read = state.Read();
            var topic = Topic(c, read.Topics.GetValueOrDefault(brandId) ?? [], read.TopicOrder.GetValueOrDefault(brandId) ?? [], DateOnly.FromDateTime(local));
            var visual = ContentService.PickVisual(c.ImageStyle == "photo" ? "people" : c.VisualMix, created);
            var copy = await content.AutopilotCopy(brand, topic, networks, local, c, ct, visual);
            var design = NextStyle(brandId, c);
            var asset = await content.PremiumCreative(brand, copy.Headline, copy.Kicker, copy.Direction, c.ImageStyle, c.LookNotes, c.Logo, ct, design, visual);
            state.AddSpend(ContentService.PremiumImageCost);
            var caption = copy.Caption.Length > Rules.CaptionLimit(networks) ? copy.Caption[..Rules.CaptionLimit(networks)] : copy.Caption;
            var post = new Post { BrandId = brandId, CreatedBy = Post.AutopilotUser, Title = copy.Title[..Math.Min(copy.Title.Length, 160)], Platform = string.Join(',', networks), Caption = caption, AssetId = asset.Id, Status = "InReview", ScheduledAt = slot };
            db.Posts.Add(post);
            await db.SaveChangesAsync(ct);
            db.Audit.Add(new AuditEntry { BrandId = brandId, PostId = post.Id, Action = $"Autopilot wrote \"{post.Title}\" for {local:ddd d MMM HH:mm}; awaiting approval" });
            await db.SaveChangesAsync(ct);
            state.Update(s =>
            {
                (s.Topics.TryGetValue(brandId, out var t) ? t : s.Topics[brandId] = [])[topic] = DateOnly.FromDateTime(local).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var picked = s.TopicOrder.TryGetValue(brandId, out var po) ? po : s.TopicOrder[brandId] = [];
                picked.Add(topic); if (picked.Count > 200) picked.RemoveRange(0, picked.Count - 200);
                s.Posts[post.Id] = new AutopilotPostMeta(topic, copy.Kicker, copy.Direction, DateTime.UtcNow, design?.Id ?? "");
                foreach (var old in s.Posts.Where(p => p.Value.CreatedAt < DateTime.UtcNow.AddDays(-90)).Select(p => p.Key).ToList()) s.Posts.Remove(old);
            });
            created++;
        }
        return created;
    }

    // Approved Autopilot posts go into their slot, or the next free one when the slot has passed.
    public async Task<string> Book(Post post, CancellationToken ct)
    {
        // Its own slot unless another post is already booked for that minute (e.g. a restored post whose slot was refilled).
        var when = post.ScheduledAt is { } s && s > DateTime.UtcNow.AddMinutes(2) && await Clash(db, post.BrandId, post.Id, s, ct) is null ? s : await NextFreeSlot(post.BrandId, post.Id, ct);
        Rules.Require(when.HasValue, "No free posting slot in the next 60 days. Add posting times under Settings, Autopilot.");
        await Publisher.CheckReady(db, metricoolSettings, metricool, config, post, when!.Value, ct);
        post.Status = "Scheduled"; post.ScheduledAt = when; post.Error = "";
        return TimeZoneInfo.ConvertTimeFromUtc(when.Value, AutopilotSettings.Zone(settings.Current.TimeZone)).ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture);
    }

    // Confirms with Metricool that sent posts actually went live, and records each network's public link or error.
    public async Task CheckLive(CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-7);
        var posts = await db.Posts.Where(p => (p.Status == "Published" || p.Status == "NeedsAttention") && p.PublishedAt > since && p.RemoteId.Contains("metricool:")).ToListAsync(ct);
        foreach (var post in posts)
        {
            var deliveries = post.Deliveries;
            var pending = deliveries.Where(d => d.Value.State == "sent" && d.Value.Id.StartsWith("metricool:")).ToList();
            if (pending.Count == 0) continue;
            var mapped = await db.Accounts.SingleOrDefaultAsync(x => x.BrandId == post.BrandId && x.Platform == MetricoolClient.Platform, ct);
            if (mapped is null) continue;
            var changed = new List<string>();
            foreach (var (network, d) in pending)
            {
                MetricoolClient.ProviderState[] providers;
                try { providers = await metricool.Post(mapped.ExternalId, d.Id["metricool:".Length..], ct); } catch (RuleException) { continue; }
                var p = providers.FirstOrDefault(x => x.Network == network) ?? (providers.Length == 1 ? providers[0] : null);
                if (p is null) continue;
                if (p.Status == "PUBLISHED") { deliveries[network] = d with { State = "live", Url = p.Url.StartsWith("https://") ? p.Url : "", At = DateTime.UtcNow }; changed.Add($"live on {network}"); }
                else if (p.Status == "ERROR") { deliveries[network] = d with { State = "failed", Error = $"Metricool could not publish it: {(p.Detail.Length > 0 ? p.Detail : "check the post in Metricool")}.", At = DateTime.UtcNow }; changed.Add($"failed on {network}"); }
            }
            if (changed.Count == 0) continue;
            post.RemoteId = Delivery.Write(deliveries);
            var failed = post.Networks.Where(n => deliveries.GetValueOrDefault(n)?.State is "failed" or "unknown" or null).ToArray();
            post.Status = failed.Length == 0 ? "Published" : "NeedsAttention";
            post.Error = string.Join(" ", failed.Select(n => $"{n}: {deliveries.GetValueOrDefault(n)?.Error ?? "not sent"}"));
            post.Version++; post.UpdatedAt = DateTime.UtcNow;
            db.Audit.Add(new AuditEntry { BrandId = post.BrandId, PostId = post.Id, Action = "Metricool: " + string.Join(", ", changed) });
            await db.SaveChangesAsync(ct);
        }
    }
}

public class AutopilotWorker(IServiceScopeFactory scopes, IConfiguration config, AutopilotSettings settings, AutopilotState state, ILogger<AutopilotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(config.GetValue("Autopilot:IntervalSeconds", 20)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await Cycle(stoppingToken); }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning("Autopilot cycle failed ({Type})", e.GetType().Name); }
        }
    }

    private async Task Cycle(CancellationToken ct)
    {
        var c = settings.Current;
        var zone = AutopilotSettings.Zone(c.TimeZone);
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        var today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var s = state.Read();
        var due = s.Requested.ToList();
        if (!c.Paused && settings.Saved && TimeOnly.FromDateTime(now) >= TimeOnly.ParseExact(c.WriteAt, "HH:mm", CultureInfo.InvariantCulture))
            due.AddRange(c.BrandIds.Where(b => s.LastRun.GetValueOrDefault(b) != today));
        foreach (var brandId in due.Distinct())
        {
            using var scope = scopes.CreateScope();
            var autopilot = scope.ServiceProvider.GetRequiredService<AutopilotService>();
            var name = (await scope.ServiceProvider.GetRequiredService<MarketingDb>().Brands.FindAsync([brandId], ct))?.Name ?? $"Brand {brandId}";
            // Marked as run for today first, so a failing run isn't retried every few seconds; "running" lasts until it ends.
            state.Update(x => { x.LastRun[brandId] = today; if (!x.Requested.Contains(brandId)) x.Requested.Add(brandId); });
            try
            {
                var created = await autopilot.Fill(brandId, ct);
                state.Note(created == 0 ? $"{name}: every posting slot in the next {c.AheadDays} days already has a post." : $"{name}: wrote {created} post{(created == 1 ? "" : "s")} with premium creatives; they are waiting in Approvals.");
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                state.Note(e is RuleException ? e.Message : $"{name}: Autopilot could not finish this run. It will try again tomorrow, or press Run now.");
                logger.LogWarning("Autopilot run for brand {Brand} failed ({Type})", brandId, e.GetType().Name);
            }
            finally { state.Update(x => x.Requested.Remove(brandId)); }
        }

        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarketingDb>();
            var autopilot = scope.ServiceProvider.GetRequiredService<AutopilotService>();
            if (config.GetValue<bool>("Publishing:Enabled"))
                foreach (var post in await db.Posts.Where(p => p.Status == "Approved" && p.CreatedBy == Post.AutopilotUser).ToListAsync(ct))
                {
                    try
                    {
                        var when = await autopilot.Book(post, ct);
                        post.Version++; post.UpdatedAt = DateTime.UtcNow;
                        db.Audit.Add(new AuditEntry { BrandId = post.BrandId, PostId = post.Id, Action = $"Approved → Scheduled for {when}" });
                    }
                    catch (RuleException e) { if (post.Error != e.Message) { post.Error = e.Message; post.Version++; } }
                    await db.SaveChangesAsync(ct);
                }
            if (s.LastLiveCheck is null || s.LastLiveCheck < DateTime.UtcNow.AddSeconds(-config.GetValue("Autopilot:LiveCheckSeconds", 600)))
            {
                state.Update(x => x.LastLiveCheck = DateTime.UtcNow);
                await autopilot.CheckLive(ct);
            }
        }
    }
}
