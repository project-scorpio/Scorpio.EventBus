using System.Threading;
using System.Threading.Tasks;

namespace Scorpio.EventBus
{
    /// <summary>
    /// Handles events of a specific static type.
    /// </summary>
    /// <typeparam name="TEvent">The event type handled by this handler.</typeparam>
    public interface IEventHandler<TEvent>
        where TEvent : class
    {
        /// <summary>
        /// Handles one event.
        /// </summary>
        /// <param name="eventData">The event instance. It is never <see langword="null"/>.</param>
        /// <param name="cancellationToken">The token that cancels the dispatch.</param>
        /// <returns>A task that completes when handling has finished.</returns>
        Task HandleAsync(TEvent eventData, CancellationToken cancellationToken = default);
    }
}
