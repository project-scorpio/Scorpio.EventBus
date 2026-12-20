using System;

using Microsoft.Extensions.DependencyInjection.Extensions;

using Scorpio.EventBus;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>
    /// Dependency injection registrations for Scorpio.EventBus.
    /// </summary>
    public static class EventBusServiceCollectionExtensions
    {
        /// <summary>
        /// Registers the in-process <see cref="IEventBus"/> as a singleton.
        /// Repeated calls do not create multiple buses and do not replace an existing registration.
        /// </summary>
        /// <param name="services">The service collection to update.</param>
        /// <returns>The same service collection.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
        public static IServiceCollection AddScorpioEventBus(this IServiceCollection services)
        {
            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            services.TryAddSingleton<IEventBus, LocalEventBus>();
            return services;
        }

        /// <summary>
        /// Explicitly registers a handler subscription owned by the dependency injection container.
        /// Each matching publication creates a new scope and resolves the handler in that scope.
        /// Repeated calls represent repeated subscriptions and are not deduplicated.
        /// </summary>
        /// <typeparam name="TEvent">The exact event type handled by the registration.</typeparam>
        /// <typeparam name="THandler">The handler implementation type.</typeparam>
        /// <param name="services">The service collection to update.</param>
        /// <param name="lifetime">
        /// The handler's dependency injection lifetime. The default is
        /// <see cref="ServiceLifetime.Transient"/>. Only one handler instance is resolved per
        /// matching publication; singleton handlers must be thread-safe and must not depend on scoped services.
        /// </param>
        /// <returns>The same service collection.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="lifetime"/> is not a supported lifetime.</exception>
        public static IServiceCollection AddEventHandler<TEvent, THandler>(
            this IServiceCollection services,
            ServiceLifetime lifetime = ServiceLifetime.Transient)
            where TEvent : class
            where THandler : class, IEventHandler<TEvent>
        {
            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            if (lifetime != ServiceLifetime.Transient
                && lifetime != ServiceLifetime.Scoped
                && lifetime != ServiceLifetime.Singleton)
            {
                throw new ArgumentOutOfRangeException(nameof(lifetime), lifetime, "The handler lifetime must be Transient, Scoped, or Singleton.");
            }

            services.AddSingleton<EventHandlerRegistration>(new EventHandlerRegistration<TEvent, THandler>());
            services.Add(new ServiceDescriptor(typeof(THandler), typeof(THandler), lifetime));
            return services;
        }
    }
}
