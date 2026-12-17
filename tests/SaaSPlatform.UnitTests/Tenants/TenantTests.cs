using SaaSPlatform.Core.Tenants;
using Shouldly;

namespace SaaSPlatform.UnitTests.Tenants;

public class TenantTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Acme", "acme")]
    [InlineData("Acme Ltd.", "acme-ltd")]
    [InlineData("  ACME   ltd  ", "acme-ltd")]
    [InlineData("Tata & Sons", "tata-sons")]
    [InlineData("42 Labs!", "42-labs")]
    public void Slug_is_lowercase_with_single_dashes(string name, string expected)
    {
        SlugGenerator.FromName(name).ShouldBe(expected);
    }

    [Fact]
    public void A_new_tenant_starts_on_the_free_plan()
    {
        var tenant = Tenant.Create("  Acme Ltd  ", Now);

        tenant.Name.ShouldBe("Acme Ltd");
        tenant.Slug.ShouldBe("acme-ltd");
        tenant.Plan.ShouldBe(Plan.Free);
        tenant.CreatedAt.ShouldBe(Now);
        tenant.Id.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    public void A_name_without_letters_or_digits_is_rejected(string name)
    {
        Should.Throw<ArgumentException>(() => Tenant.Create(name, Now));
    }

    [Fact]
    public void A_name_longer_than_100_characters_is_rejected()
    {
        Should.Throw<ArgumentException>(() => Tenant.Create(new string('a', 101), Now));
    }
}
