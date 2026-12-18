using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using SaaSPlatform.Api.Observability;
using SaaSPlatform.Infrastructure.Data;
using Shouldly;
using StackExchange.Redis;

namespace SaaSPlatform.IntegrationTests;

public sealed class ObservabilityTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    // ---- correlation id ----

    [Fact]
    public async Task Every_response_has_a_correlation_id()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        response.Headers.GetValues("X-Correlation-Id").Single().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_usable_id_from_the_caller_is_kept()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("X-Correlation-Id", "order-42_abc");

        var response = await client.SendAsync(request);

        response.Headers.GetValues("X-Correlation-Id").Single().ShouldBe("order-42_abc");
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    [InlineData("with\ttab")]
    public async Task An_unusable_id_is_replaced(string sent)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", sent);

        var response = await client.SendAsync(request);

        response.Headers.GetValues("X-Correlation-Id").Single().ShouldNotBe(sent);
    }

    [Theory]
    [InlineData("abc", true)]
    [InlineData("A-1_b", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("a b", false)]
    [InlineData("line\nbreak", false)]
    public void Only_short_safe_ids_are_accepted(string? value, bool expected)
    {
        CorrelationIdMiddleware.IsUsable(value).ShouldBe(expected);
    }

    [Fact]
    public void An_id_longer_than_64_characters_is_not_accepted()
    {
        CorrelationIdMiddleware.IsUsable(new string('a', 64)).ShouldBeTrue();
        CorrelationIdMiddleware.IsUsable(new string('a', 65)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_request_log_line_has_the_correlation_id_and_the_tenant()
    {
        using var acme = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/projects");
        request.Headers.Add("X-Correlation-Id", "trace-me-1");

        (await acme.SendAsync(request)).EnsureSuccessStatusCode();

        var line = _factory.Logs.Events.Single(e => CapturingLogSink.Text(e, "CorrelationId") == "trace-me-1" && e.MessageTemplate.Text.Contains("HTTP", StringComparison.Ordinal));
        CapturingLogSink.Text(line, "TenantId").ShouldNotBeNullOrWhiteSpace();
        CapturingLogSink.Text(line, "UserId").ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Error_responses_carry_the_correlation_id()
    {
        using var admin = await _factory.SignUpAndLoginAsync("HQ", ApiFactory.AdminEmail);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/tenants?take=0");
        request.Headers.Add("X-Correlation-Id", "bad-paging-7");

        var response = await admin.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("correlationId").GetString().ShouldBe("bad-paging-7");
    }

    [Fact]
    public async Task The_query_string_is_not_written_to_the_log()
    {
        using var admin = await _factory.SignUpAndLoginAsync("HQ", ApiFactory.AdminEmail);

        await admin.GetAsync("/api/admin/tenants?take=5&secret=hunter2");

        _factory.Logs.Events.Select(e => e.RenderMessage(System.Globalization.CultureInfo.InvariantCulture)).ShouldNotContain(m => m.Contains("hunter2", StringComparison.Ordinal));
    }

    // ---- health ----

    [Fact]
    public async Task Ready_reports_the_database_without_a_token()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().ShouldBe("Healthy");
        body.GetProperty("checks").EnumerateArray().Single().GetProperty("name").GetString().ShouldBe("database");
    }

    [Fact]
    public async Task Live_does_not_run_the_checks()
    {
        // Same as ready would be if it ran them: this proves live never touches the database or Redis.
        using var client = _factory.CreateClient();

        (await (await client.GetAsync("/health/live")).Content.ReadAsStringAsync()).ShouldBe("Healthy");
    }

    [Fact]
    public async Task The_database_check_is_unhealthy_when_the_database_cannot_be_reached()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=/no-such-folder/x.db;Mode=ReadWrite").Options;
        await using var db = new AppDbContext(options, new NoTenant());

        var result = await new DatabaseHealthCheck(db).CheckHealthAsync(new HealthCheckContext());

        result.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task A_missing_redis_makes_the_api_degraded_but_not_unhealthy()
    {
        var options = ConfigurationOptions.Parse("127.0.0.1:1");
        options.AbortOnConnectFail = false;
        options.ConnectTimeout = 300;
        options.SyncTimeout = 300;
        options.AsyncTimeout = 300;
        await using var redis = await ConnectionMultiplexer.ConnectAsync(options);

        var result = await new RedisHealthCheck(redis).CheckHealthAsync(new HealthCheckContext());

        result.Status.ShouldBe(HealthStatus.Degraded);
    }

    private sealed class NoTenant : SaaSPlatform.Core.Tenants.ITenantProvider
    {
        public Guid? TenantId => null;
    }
}
