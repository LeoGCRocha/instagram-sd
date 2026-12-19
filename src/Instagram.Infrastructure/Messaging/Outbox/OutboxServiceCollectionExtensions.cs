using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Instagram.Infrastructure.Messaging.Outbox;

public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// Registers the outbox store and the relay hosted service. The host provides persistence
    /// (<c>AddPersistence</c>) and the <c>IAmazonSQS</c> client.
    /// </summary>
    public static IServiceCollection AddOutboxRelay(this IServiceCollection services, OutboxRelayOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(options);
        services.AddSingleton<IOutboxStore, OutboxStore>();
        services.AddHostedService<OutboxRelay>();

        return services;
    }
}
