using System.Text.Json;

namespace Zapim.Marketing;

// A saved design style ("trained prompt") for one brand: written style rules plus uploaded theme designs and reference
// images. Every image made with the style sends those pictures to the image model as references, so posts keep the
// same look. Layout "overlay": the AI paints artwork in the style and Studio sets headline, logo and website as real text.
// Layout "full": the AI draws the whole post (headline included) in the style of the theme designs.
public record DesignStyle
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
    public int BrandId { get; init; }
    public string Name { get; init; } = "";
    public string Layout { get; init; } = "overlay";
    public string Prompt { get; init; } = "";
    public string Avoid { get; init; } = "";
    public string[] ThemeAssetIds { get; init; } = [];
    public string[] ReferenceAssetIds { get; init; } = [];
    public bool Logo { get; init; } = true;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; init; } = DateTime.UtcNow;
    public string[] Images => [.. ThemeAssetIds, .. ReferenceAssetIds];
}

// A brand's master visual prompt: the brand-wide art direction (palette, typography, people, finish, things to avoid)
// added to every premium image of the brand, Autopilot's included, with or without a design style.
// Phone and Email are printed in the footer of AI-designed posts (with the brand website).
public record BrandMaster(string Prompt = "", string Avoid = "", DateTime UpdatedAt = default, string Phone = "", string Email = "");
public record BrandMasterInput(string Prompt = "", string Avoid = "", string Phone = "", string Email = "");

public record DesignStyleInput(string Name = "", string Layout = "overlay", string Prompt = "", string Avoid = "", string[]? ThemeAssetIds = null, string[]? ReferenceAssetIds = null, bool Logo = true);

// Styles are kept in design-styles.json in the storage folder (no schema changes; see CLAUDE.md).
public class DesignStyles(Storage storage)
{
    public const int MaxImages = 8;
    public static readonly string[] Layouts = ["overlay", "full"];
    private readonly Lock gate = new();
    private string FilePath => Path.Combine(storage.Root, "design-styles.json");

    private List<DesignStyle> Load() => File.Exists(FilePath) ? JsonSerializer.Deserialize<List<DesignStyle>>(File.ReadAllText(FilePath)) ?? [] : [];
    public List<DesignStyle> All() { lock (gate) return Load(); }
    public List<DesignStyle> ForBrand(int brandId) => All().Where(s => s.BrandId == brandId).OrderBy(s => s.Name).ToList();
    public DesignStyle? Find(string id) => All().FirstOrDefault(s => s.Id == id);

    public const int MasterLimit = 10000, MasterAvoidLimit = 3000;
    private string MasterPath => Path.Combine(storage.Root, "design-master.json");
    private Dictionary<int, BrandMaster> LoadMasters() => File.Exists(MasterPath) ? JsonSerializer.Deserialize<Dictionary<int, BrandMaster>>(File.ReadAllText(MasterPath)) ?? [] : [];
    public BrandMaster Master(int brandId) { lock (gate) return LoadMasters().GetValueOrDefault(brandId) ?? new BrandMaster(); }

    // Saving an empty prompt and avoid list removes the brand's master prompt.
    public BrandMaster SaveMaster(int brandId, BrandMasterInput i)
    {
        var prompt = (i.Prompt ?? "").Trim(); var avoid = (i.Avoid ?? "").Trim(); var phone = (i.Phone ?? "").Trim(); var email = (i.Email ?? "").Trim();
        Rules.Require(phone.Length <= 30 && System.Text.RegularExpressions.Regex.IsMatch(phone, @"^[+0-9 ()\-]*$"), "Enter the phone number with digits, spaces, + ( ) or - only (up to 30 characters).");
        Rules.Require(email.Length == 0 || (email.Length <= 100 && System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")), "Enter a valid email address.");
        Rules.Require(prompt.Length <= MasterLimit && avoid.Length <= MasterAvoidLimit, $"Keep the master prompt under {MasterLimit:N0} characters and the things to avoid under {MasterAvoidLimit:N0}.");
        lock (gate)
        {
            var all = LoadMasters();
            var master = new BrandMaster(prompt, avoid, DateTime.UtcNow, phone, email);
            var empty = prompt.Length == 0 && avoid.Length == 0 && phone.Length == 0 && email.Length == 0;
            if (empty) all.Remove(brandId); else all[brandId] = master;
            File.WriteAllText(MasterPath, JsonSerializer.Serialize(all));
            return empty ? new BrandMaster() : master;
        }
    }

    public static void Validate(DesignStyleInput i, IReadOnlyCollection<string> brandImages)
    {
        Rules.Require(i.Name.Trim().Length is > 0 and <= 60, "Name the style (up to 60 characters).");
        Rules.Require(Layouts.Contains(i.Layout), "Choose how text is added to the design.");
        Rules.Require(i.Prompt.Length <= 3000 && i.Avoid.Length <= 1000, "Keep the style description under 3,000 characters and the things to avoid under 1,000.");
        var images = (i.ThemeAssetIds ?? []).Concat(i.ReferenceAssetIds ?? []).ToArray();
        Rules.Require(images.Length <= MaxImages, $"Use at most {MaxImages} images per style (theme designs and references together).");
        Rules.Require(images.Distinct().Count() == images.Length && images.All(brandImages.Contains), "Use images uploaded to this brand (JPEG or PNG).");
        Rules.Require(images.Length > 0 || i.Prompt.Trim().Length >= 20, "Upload at least one theme design or reference image, or describe the style in at least 20 characters.");
        Rules.Require(i.Layout != "full" || (i.ThemeAssetIds ?? []).Length > 0, "A style where the AI draws the whole post needs at least one theme design to copy.");
    }

    public DesignStyle Save(int brandId, string? id, DesignStyleInput i)
    {
        lock (gate)
        {
            var all = Load();
            var old = id is null ? null : all.FirstOrDefault(s => s.Id == id && s.BrandId == brandId) ?? throw new RuleException("Design style not found.", 404);
            Rules.Require(!all.Any(s => s.BrandId == brandId && s.Id != old?.Id && string.Equals(s.Name, i.Name.Trim(), StringComparison.OrdinalIgnoreCase)), "This brand already has a style with that name.");
            Rules.Require(old is not null || all.Count(s => s.BrandId == brandId) < 30, "A brand can have up to 30 design styles.");
            var style = (old ?? new DesignStyle { BrandId = brandId }) with
            {
                Name = i.Name.Trim(), Layout = i.Layout, Prompt = i.Prompt.Trim(), Avoid = i.Avoid.Trim(), Logo = i.Logo,
                ThemeAssetIds = i.ThemeAssetIds ?? [], ReferenceAssetIds = i.ReferenceAssetIds ?? [], UpdatedAt = DateTime.UtcNow
            };
            all.RemoveAll(s => s.Id == style.Id); all.Add(style);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(all));
            return style;
        }
    }

    public void Delete(int brandId, string id)
    {
        lock (gate)
        {
            var all = Load();
            Rules.Require(all.RemoveAll(s => s.Id == id && s.BrandId == brandId) > 0, "Design style not found.", 404);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(all));
        }
    }
}
