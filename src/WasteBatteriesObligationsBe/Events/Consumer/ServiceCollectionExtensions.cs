using Amazon;
using Amazon.SQS;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;

namespace WasteBatteriesObligationsBe.Events.Consumer;

[ExcludeFromCodeCoverage]
public static class ServiceCollectionExtensions
{
    // sectionName is the consumer's own settings. EventConsumerDefault is applied first and this section
    // replaces any value it also sets. queueName, when set, is the queue that URL must name.
    // Call once per queue. Consumers in one process share one SQS endpoint.
    public static IServiceCollection AddEventConsumer(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName,
        string? queueName = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);

        services.TryAddSingleton<EventDispatcher>();
        services.AddSingleton<IValidateOptions<EventConsumerOptions>>(
            new EventConsumerOptionsValidator(configuration, sectionName, queueName));
        services.AddOptions<EventConsumerOptions>(sectionName)
            .Configure(consumerOptions => Apply(configuration, sectionName, consumerOptions))
            .ValidateOnStart();

        var options = new EventConsumerOptions();
        Apply(configuration, sectionName, options);
        if (options.Enabled)
        {
            RequireSharedEndpoint(services, options.ServiceUrl);
            services.TryAddSingleton(new EventSqsEndpoint(options.ServiceUrl ?? ""));
            services.TryAddSingleton<IAmazonSQS>(_ => CreateClient(options));
            services.TryAddSingleton<IEventQueue, SqsEventQueue>();
        }

        services.AddSingleton<IHostedService>(provider => CreateConsumer(provider, sectionName));
        return services;
    }

    internal static IServiceCollection AddEventHandler<THandler>(this IServiceCollection services)
        where THandler : class, IEventHandler
    {
        services.AddSingleton<IEventHandler, THandler>();
        return services;
    }

    private static void Apply(IConfiguration configuration, string sectionName, EventConsumerOptions options)
    {
        configuration.GetSection(EventConsumerDefaults.SectionName).Bind(options);
        configuration.GetSection(sectionName).Bind(options);
    }

    private static EventConsumer CreateConsumer(IServiceProvider provider, string sectionName)
    {
        var consumerOptions = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(sectionName);
        IEventQueue? queue = null;
        if (consumerOptions.Enabled)
        {
            queue = provider.GetRequiredService<IEventQueue>();
        }

        return new EventConsumer(
            sectionName,
            Options.Create(consumerOptions),
            provider.GetRequiredService<EventDispatcher>(),
            provider.GetRequiredService<ILogger<EventConsumer>>(),
            queue);
    }

    private static void RequireSharedEndpoint(IServiceCollection services, string serviceUrl)
    {
        var existing = services
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<EventSqsEndpoint>()
            .FirstOrDefault();
        if (existing is not null
            && !string.Equals(existing.ServiceUrl, serviceUrl ?? "", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Event consumers in one process share one SQS endpoint. Set the same ServiceUrl on each consumer, or leave it empty in CDP.");
        }
    }

    private static AmazonSQSClient CreateClient(EventConsumerOptions consumer)
    {
        var config = new AmazonSQSConfig();
        if (string.IsNullOrWhiteSpace(consumer.ServiceUrl))
        {
            config.RegionEndpoint = RegionEndpoint.EUWest2;
        }
        else
        {
            // ServiceURL and RegionEndpoint cannot both be set. AuthenticationRegion keeps signing on eu-west-2.
            config.ServiceURL = consumer.ServiceUrl;
            config.AuthenticationRegion = RegionEndpoint.EUWest2.SystemName;
        }

        return new AmazonSQSClient(config);
    }

    private sealed class EventSqsEndpoint(string serviceUrl)
    {
        public string ServiceUrl { get; } = serviceUrl;
    }
}
