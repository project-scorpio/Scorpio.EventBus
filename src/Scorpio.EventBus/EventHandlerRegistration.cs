using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

namespace Scorpio.EventBus
{
    internal delegate Task EventHandlerInvoker(object eventData, CancellationToken cancellationToken);

    internal abstract class EventHandlerRegistration
    {
        public abstract Type EventType { get; }

        public abstract EventHandlerInvoker CreateInvoker(IServiceScopeFactory scopeFactory);
    }

    internal sealed class EventHandlerRegistration<TEvent, THandler> : EventHandlerRegistration
        where TEvent : class
        where THandler : class, IEventHandler<TEvent>
    {
        public override Type EventType => typeof(TEvent);

        public override EventHandlerInvoker CreateInvoker(IServiceScopeFactory scopeFactory)
        {
            if (scopeFactory == null)
            {
                throw new ArgumentNullException(nameof(scopeFactory));
            }

            return async (eventData, cancellationToken) =>
            {
                using (var scope = scopeFactory.CreateScope())
                {
                    var handler = scope.ServiceProvider.GetRequiredService<THandler>();
                    await (handler.HandleAsync((TEvent)eventData, cancellationToken)
                        ?? throw new InvalidOperationException(
                            $"Event handler '{typeof(THandler).FullName}' returned a null Task from HandleAsync."))
                        .ConfigureAwait(false);
                }
            };
        }
    }
}
