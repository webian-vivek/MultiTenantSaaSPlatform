using SaaSPlatform.Core.Tenants;
using Shouldly;

namespace SaaSPlatform.UnitTests.Tenants;

public class PlanLimitsTests
{
    [Fact]
    public void Free_allows_3_users_and_5_projects()
    {
        var limit = PlanLimits.For(Plan.Free);

        limit.MaxUsers.ShouldBe(3);
        limit.MaxProjects.ShouldBe(5);
    }

    [Fact]
    public void Pro_allows_25_users_and_unlimited_projects()
    {
        var limit = PlanLimits.For(Plan.Pro);

        limit.MaxUsers.ShouldBe(25);
        limit.MaxProjects.ShouldBeNull();
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(2, 0, true)]
    [InlineData(3, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, false)] // 1 user + 2 pending invitations fill all 3 seats
    [InlineData(2, 1, false)]
    public void Pending_invitations_use_up_seats(int users, int pending, bool canAdd)
    {
        new TenantUsage(Plan.Free, users, pending, Projects: 0).CanAddUser.ShouldBe(canAdd);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(9, false)]
    public void Free_stops_at_5_projects(int projects, bool canCreate)
    {
        new TenantUsage(Plan.Free, 1, 0, projects).CanCreateProject.ShouldBe(canCreate);
    }

    [Fact]
    public void Pro_has_no_project_limit_but_still_has_a_user_limit()
    {
        new TenantUsage(Plan.Pro, 1, 0, Projects: 10_000).CanCreateProject.ShouldBeTrue();
        new TenantUsage(Plan.Pro, 25, 0, Projects: 0).CanAddUser.ShouldBeFalse();
    }
}
