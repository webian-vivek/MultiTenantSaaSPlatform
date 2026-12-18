using Hangfire;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using StackExchange.Redis;
using SaaSPlatform.Core.Usage;
using SaaSPlatform.Infrastructure.Caching;
using SaaSPlatform.Infrastructure.Jobs;
using SaaSPlatform.Infrastructure.Usage;
using SaaSPlatform.Core.Billing;
using SaaSPlatform.Core.Notifications;
using SaaSPlatform.Infrastructure.Billing;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Identity;
using SaaSPlatform.Infrastructure.Notifications;
using SaaSPlatform.Infrastructure.Tenants;

namespace SaaSPlatform.Infrastructure;

public static class DependencyInjection
{
    // Registers everything the Infrastructure project provides, so Program.cs stays short.
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is missing.");

        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<SignupService>();
        services.AddScoped<PlanService>();
        services.AddScoped<TenantUserService>();
        services.AddScoped<InvitationService>();
        AddNotifications(services, configuration);

        var razorpay = configuration.GetSection(RazorpayOptions.SectionName).Get<RazorpayOptions>() ?? new RazorpayOptions();
        services.Configure<RazorpayOptions>(configuration.GetSection(RazorpayOptions.SectionName));
        services.AddHttpClient<IPaymentGateway, RazorpayPaymentGateway>(http =>
        {
            http.BaseAddress = new Uri(razorpay.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddScoped<BillingService>();
        AddCachingAndUsage(services, configuration);
        AddBackgroundJobs(services, configuration, connectionString);

        // AddIdentityCore (not AddIdentity) because this is an API with JWT tokens: no cookies, no login pages.
        services.AddIdentityCore<AppUser>(options =>
            {
                // Email is the login name, so it must be unique across all tenants.
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager(); // gives CheckPasswordSignInAsync, which counts failed attempts and locks the account

        return services;
    }

    /// <summary>
    /// The HttpClient that calls DistributedNotificationService. Polly (through the resilience handler) retries
    /// network errors, timeouts and 5xx answers 3 times, waiting longer each time. It is safe to retry a POST
    /// because every email carries an Idempotency-Key.
    /// </summary>
    public static IHttpClientBuilder AddNotificationServiceClient(this IServiceCollection services, NotificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        var client = services.AddHttpClient<INotificationSender, NotificationServiceSender>(http => http.BaseAddress = new Uri(options.BaseUrl));
        client.AddResilienceHandler("notification-service", pipeline =>
        {
            pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = 3,
                Delay = options.RetryDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
            });
            pipeline.AddTimeout(TimeSpan.FromSeconds(10));
        });
        return client;
    }

    private static void AddNotifications(IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(NotificationOptions.SectionName).Get<NotificationOptions>() ?? new NotificationOptions();

        if (options.Enabled)
        {
            services.AddNotificationServiceClient(options);
        }
        else
        {
            services.AddSingleton<INotificationSender, LogOnlyNotificationSender>();
        }
    }

    private static void AddCachingAndUsage(IServiceCollection services, IConfiguration configuration)
    {
        var redis = configuration.GetConnectionString("Redis");

        services.AddHybridCache();
        services.AddScoped<TenantPlanCache>();
        services.AddScoped<UsageService>();
        services.AddScoped<SaaSPlatform.Infrastructure.Admin.AdminService>();
        services.TryAddSingleton(TimeProvider.System);

        if (string.IsNullOrWhiteSpace(redis))
        {
            // No Redis: the plan cache stays in memory and the counter is in memory too (fine for one instance).
            services.AddSingleton<InMemoryUsageCounter>();
            services.AddSingleton<IUsageCounter>(sp => sp.GetRequiredService<InMemoryUsageCounter>());
            return;
        }

        services.AddStackExchangeRedisCache(options => options.Configuration = redis);
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var options = ConfigurationOptions.Parse(redis);
            options.AbortOnConnectFail = false; // start even if Redis is down, and keep trying to connect
            options.ConnectTimeout = 2000;
            options.SyncTimeout = 2000;
            options.AsyncTimeout = 2000;
            return ConnectionMultiplexer.Connect(options);
        });
        services.AddSingleton<IUsageCounter, RedisUsageCounter>();
    }

    private static void AddBackgroundJobs(IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        services.AddScoped<ExpiryEmailJob>();
        services.AddScoped<ExpireSubscriptionsJob>();
        services.AddScoped<FlushUsageJob>();

        if (!configuration.GetValue("Hangfire:Enabled", true))
        {
            // Tests and small setups: no Hangfire. The email is sent right away instead of queued.
            services.AddScoped<IExpiryNotifier, InlineExpiryNotifier>();
            return;
        }

        services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(connectionString));
        services.AddHangfireServer();
        services.AddScoped<IExpiryNotifier, HangfireExpiryNotifier>();
    }
}
