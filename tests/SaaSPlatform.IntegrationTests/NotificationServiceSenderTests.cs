using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Core.Notifications;
using SaaSPlatform.Infrastructure;
using SaaSPlatform.Infrastructure.Notifications;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

/// <summary>The real HTTP sender and its Polly retries, against a stub that plays DistributedNotificationService.</summary>
public sealed class NotificationServiceSenderTests
{
    private static readonly EmailMessage Email = new("ravi@acme.test", "inv-1", "Hello", "Body text", "invitation-1");

    [Fact]
    public async Task It_posts_the_email_with_the_idempotency_key()
    {
        var stub = new StubHandler(HttpStatusCode.Accepted);
        using var provider = Build(stub);

        await provider.GetRequiredService<INotificationSender>().SendAsync(Email, CancellationToken.None);

        var call = stub.Calls.Single();
        call.Method.ShouldBe(HttpMethod.Post);
        call.Uri.ToString().ShouldBe("http://notifications.test/api/notifications");
        call.IdempotencyKey.ShouldBe("invitation-1");
        using var json = JsonDocument.Parse(call.Body);
        json.RootElement.GetProperty("channel").GetInt32().ShouldBe(1);
        json.RootElement.GetProperty("recipient").GetString().ShouldBe("ravi@acme.test");
        json.RootElement.GetProperty("category").GetString().ShouldBe("transactional");
    }

    [Fact]
    public async Task It_retries_server_errors_and_succeeds_when_the_service_recovers()
    {
        var stub = new StubHandler(HttpStatusCode.ServiceUnavailable, HttpStatusCode.BadGateway, HttpStatusCode.Accepted);
        using var provider = Build(stub);

        await provider.GetRequiredService<INotificationSender>().SendAsync(Email, CancellationToken.None);

        stub.Calls.Count.ShouldBe(3);
        stub.Calls.Select(c => c.IdempotencyKey).Distinct().Single().ShouldBe("invitation-1"); // same key every time
    }

    [Fact]
    public async Task It_gives_up_after_three_retries_and_throws()
    {
        var stub = new StubHandler(HttpStatusCode.ServiceUnavailable);
        using var provider = Build(stub);

        await Should.ThrowAsync<HttpRequestException>(
            () => provider.GetRequiredService<INotificationSender>().SendAsync(Email, CancellationToken.None));

        stub.Calls.Count.ShouldBe(4); // the first try and 3 retries
    }

    [Fact]
    public async Task It_does_not_retry_a_bad_request_because_repeating_it_cannot_help()
    {
        var stub = new StubHandler(HttpStatusCode.UnprocessableEntity);
        using var provider = Build(stub);

        await Should.ThrowAsync<HttpRequestException>(
            () => provider.GetRequiredService<INotificationSender>().SendAsync(Email, CancellationToken.None));

        stub.Calls.Count.ShouldBe(1);
    }

    private static ServiceProvider Build(StubHandler stub)
    {
        var services = new ServiceCollection();
        services.AddNotificationServiceClient(new NotificationOptions { BaseUrl = "http://notifications.test", RetryDelay = TimeSpan.FromMilliseconds(1) })
            .ConfigurePrimaryHttpMessageHandler(() => stub);
        return services.BuildServiceProvider();
    }

    private sealed record Call(HttpMethod Method, Uri Uri, string? IdempotencyKey, string Body);

    /// <summary>Answers with the given status codes in order, and repeats the last one.</summary>
    private sealed class StubHandler(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        public List<Call> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            request.Headers.TryGetValues("Idempotency-Key", out var keys);
            Calls.Add(new Call(request.Method, request.RequestUri!, keys?.SingleOrDefault(), body));

            return new HttpResponseMessage(answers[Math.Min(Calls.Count, answers.Length) - 1]);
        }
    }
}
