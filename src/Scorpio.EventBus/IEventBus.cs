using System;
using System.Threading;
using System.Threading.Tasks;

namespace Scorpio.EventBus
{
    /// <summary>
    /// Dispatches in-process events to handlers registered with dependency injection
    /// and to handlers subscribed directly on the bus.
    /// </summary>
    /// <remarks>
    /// Dispatch matches the static event type exactly and awaits each matching handler
    /// in registration order. Exceptions and cancellation are propagated to the caller.
    /// </remarks>
    public interface IEventBus
    {
        /// <summary>
        /// Publishes an event to the handlers for its static type.
        /// </summary>
        /// <typeparam name="TEvent">The exact event type to dispatch.</typeparam>
        /// <param name="eventData">The event instance passed to every handler.</param>
        /// <param name="cancellationToken">The token that cancels the dispatch.</param>
        /// <returns>A task that completes after every handler in the snapshot has completed.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="eventData"/> is <see langword="null"/>.</exception>
        Task PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
            where TEvent : class;

        /// <summary>
        /// Subscribes an instance whose lifetime is owned by the caller.
        /// The returned handle only removes the subscription; disposing it does not dispose the handler.
        /// </summary>
        /// <typeparam name="TEvent">The exact event type to subscribe to.</typeparam>
        /// <param name="handler">The handler instance to invoke.</param>
        /// <returns>An idempotent handle that removes the subscription.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        IDisposable Subscribe<TEvent>(IEventHandler<TEvent> handler)
            where TEvent : class;

        /// <summary>
        /// Subscribes an asynchronous delegate.
        /// The returned handle only removes the subscription.
        /// </summary>
        /// <typeparam name="TEvent">The exact event type to subscribe to.</typeparam>
        /// <param name="handler">The delegate to invoke for each matching event.</param>
        /// <returns>An idempotent handle that removes the subscription.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
        IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler)
            where TEvent : class;
    }
}
