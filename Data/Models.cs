using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zapim.Marketing;

public class Brand
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Website { get; set; } = "";
    public string Color { get; set; } = "#0038C9";
    public string Tone { get; set; } = "Clear, confident and helpful";
    public string Audience { get; set; } = "";
    public string Description { get; set; } = "";
    public string LogoAssetId { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class TeamUser
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    [JsonIgnore] public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "Editor";
    public bool Active { get; set; } = true;
    public List<Membership> Memberships { get; set; } = [];
}
public class Membership
{
    public int UserId { get; set; }
    public int BrandId { get; set; }
}
public class Post
{
    public int Id { get; set; }
    public int BrandId { get; set; }
    public string Title { get; set; } = "";
    public string Platform { get; set; } = "LinkedIn";
    public string Caption { get; set; } = "";
    public string AssetId { get; set; } = "";
    public string Status { get; set; } = "Draft";
    public DateTime? ScheduledAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;
    public int CreatedBy { get; set; }
    public int? ApprovedBy { get; set; }
    public string ReviewNote { get; set; } = "";
    public string RemoteId { get; set; } = "";
    public string Error { get; set; } = "";
    // The creative's type (image or PDF carousel), filled in for listings; not stored.
    [NotMapped] public string AssetType { get; set; } = "";
    // A post can go to several networks at once: Platform holds them comma-separated ("LinkedIn,Instagram").
    [NotMapped] public string[] Networks => Platform.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    // Per-network delivery results, kept as JSON in RemoteId (older posts hold a single remote ID there).
    [NotMapped] public Dictionary<string, Delivery> Deliveries => Delivery.Read(this);
    // Autopilot posts are created by the system: CreatedBy is -1 (0 is used by the starter drafts).
    [NotMapped] public bool Autopilot => CreatedBy == AutopilotUser;
    public const int AutopilotUser = -1;
}
// State: sent (handed to the network or Metricool), live (confirmed published), failed, unknown (interrupted; check the profile).
public record Delivery(string State, string Id = "", string Url = "", string Error = "", DateTime? At = null)
{
    public static Dictionary<string, Delivery> Read(Post p)
    {
        if (p.RemoteId.StartsWith('{'))
            try { return JsonSerializer.Deserialize<Dictionary<string, Delivery>>(p.RemoteId) ?? []; } catch (JsonException) { return []; }
        return p.RemoteId.Length > 0 && p.Networks.Length > 0 ? new() { [p.Networks[0]] = new("sent", p.RemoteId, "", "", p.PublishedAt) } : [];
    }
    public static string Write(Dictionary<string, Delivery> d) => JsonSerializer.Serialize(d);
}
public class SocialAccount
{
    public int Id { get; set; }
    public int BrandId { get; set; }
    public string Platform { get; set; } = "";
    public string Name { get; set; } = "";
    public string ExternalId { get; set; } = "";
    [JsonIgnore] public string ProtectedToken { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? VerifiedAt { get; set; }
}
public class Asset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int BrandId { get; set; }
    public string ContentType { get; set; } = "image/jpeg";
    public string Name { get; set; } = "creative.jpg";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
public class AuditEntry
{
    public int Id { get; set; }
    public int BrandId { get; set; }
    public int? PostId { get; set; }
    public int? UserId { get; set; }
    public string Action { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
}
public class MarketingDb(DbContextOptions<MarketingDb> options) : DbContext(options)
{
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<TeamUser> Users => Set<TeamUser>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<SocialAccount> Accounts => Set<SocialAccount>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        // Indexed strings need a bounded length on SQL Server (nvarchar(max) cannot be an index key).
        b.Entity<TeamUser>().Property(x => x.Email).HasMaxLength(254);
        b.Entity<Post>().Property(x => x.Status).HasMaxLength(32);
        b.Entity<SocialAccount>().Property(x => x.Platform).HasMaxLength(32);
        b.Entity<TeamUser>().HasIndex(x => x.Email).IsUnique();
        b.Entity<Membership>().HasKey(x => new { x.UserId, x.BrandId });
        b.Entity<TeamUser>().HasMany(x => x.Memberships).WithOne().HasForeignKey(x => x.UserId);
        b.Entity<Membership>().HasOne<Brand>().WithMany().HasForeignKey(x => x.BrandId);
        b.Entity<Post>().HasOne<Brand>().WithMany().HasForeignKey(x => x.BrandId);
        b.Entity<Post>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<Post>().HasIndex(x => new { x.Status, x.ScheduledAt });
        b.Entity<SocialAccount>().HasIndex(x => new { x.BrandId, x.Platform }).IsUnique();
    }
}
