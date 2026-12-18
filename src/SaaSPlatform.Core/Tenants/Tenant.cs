namespace SaaSPlatform.Core.Tenants;

/// <summary>
/// One customer organisation. Every project, task and user belongs to exactly one tenant,
/// and the tenant's Id is what keeps their data apart from everyone else's.
/// </summary>
public class Tenant
{
    public const int MaxNameLength = 100;

    // For EF Core.
    private Tenant()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>A URL-friendly, unique version of the name, such as "acme-ltd". Two organisations can't share one.</summary>
    public string Slug { get; private set; } = string.Empty;

    public Plan Plan { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Moves the tenant to another plan. Called when a payment succeeds or a subscription ends.</summary>
    public void ChangePlan(Plan plan) => Plan = plan;

    /// <summary>Every new organisation starts on the Free plan.</summary>
    public static Tenant Create(string name, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new ArgumentException($"The organisation name can be at most {MaxNameLength} characters.", nameof(name));
        }

        var slug = SlugGenerator.FromName(trimmed);
        if (slug.Length == 0)
        {
            throw new ArgumentException("The organisation name needs at least one letter or digit.", nameof(name));
        }

        return new Tenant
        {
            // Guid.CreateVersion7 is time-ordered, so new rows go to the end of the index instead of random pages.
            Id = Guid.CreateVersion7(now),
            Name = trimmed,
            Slug = slug,
            Plan = Plan.Free,
            CreatedAt = now,
        };
    }
}
