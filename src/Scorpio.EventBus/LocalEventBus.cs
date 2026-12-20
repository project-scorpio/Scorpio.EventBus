using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

namespace Scorpio.EventBus
{
    internal sealed class LocalEventBus : IEventBus
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly Dictionary<Type, EventHandlerInvoker[]> _registeredHandlers;
        private readonly object _manualSync = new object();
        private readonly Dictionary<Type, List<ManualSubscription>> _manualSubscriptions = new Dictionary<Type, List<ManualSubscription>>();

        public LocalEventBus(
            IServiceScopeFactory scopeFactory,
            IEnumerable<EventHandlerRegistration> registrations)
        {
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            if (registrations == null)
            {
                throw new ArgumentNullException(nameof(registrations));
            }

            var handlers = new Dictionary<Type, List<EventHandlerInvoker>>();
            foreach (var registration in registrations)
            {
                if (!handlers.TryGetValue(registration.EventType, out var invokers))
                {
                    invokers = new List<EventHandlerInvoker>();
                    handlers.Add(registration.EventType, invokers);
                }

                invokers.Add(registration.CreateInvoker(_scopeFactory));
            }

            _registeredHandlers = new Dictionary<Type, EventHandlerInvoker[]>(handlers.Count);
            foreach (var pair in handlers)
            {
                _registeredHandlers.Add(pair.Key, pair.Value.ToArray());
            }
        }

        public Task PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
            where TEvent : class
        {
            if (eventData == null)
            {
                throw new ArgumentNullException(nameof(eventData));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }

            _registeredHandlers.TryGetValue(typeof(TEvent), out var registered);

            ManualSubscription[] manual;
            lock (_manualSync)
            {
                manual = _manualSubscriptions.TryGetValue(typeof(TEvent), out var subscriptions) && subscriptions.Count > 0
                    ? subscriptions.ToArray()
                    : Array.Empty<ManualSubscription>();
            }

            if ((registered == null || registered.Length == 0) && manual.Length == 0)
            {
                return Task.CompletedTask;
            }

            return PublishCoreAsync(eventData, registered, manual, cancellationToken);
        }

        public IDisposable Subscribe<TEvent>(IEventHandler<TEvent> handler)
            where TEvent : class
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            return AddManualSubscription<TEvent>((eventData, cancellationToken) =>
            {
                return handler.HandleAsync(eventData, cancellationToken)
                    ?? throw new InvalidOperationException(
                        $"Event handler '{handler.GetType().FullName}' returned a null Task from HandleAsync.");
            });
        }

        public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler)
            where TEvent : class
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            return AddManualSubscription<TEvent>((eventData, cancellationToken) =>
            {
                return handler(eventData, cancellationToken)
                    ?? throw new InvalidOperationException("A subscribed event handler delegate returned a null Task.");
            });
        }

        private async Task PublishCoreAsync<TEvent>(
            TEvent eventData,
            EventHandlerInvoker[] registered,
            ManualSubscription[] manual,
            CancellationToken cancellationToken)
        {
            if (registered != null)
            {
                for (var index = 0; index < registered.Length; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await registered[index](eventData, cancellationToken).ConfigureAwait(false);
                }
            }

            for (var index = 0; index < manual.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await manual[index].Invoker(eventData, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        private IDisposable AddManualSubscription<TEvent>(Func<TEvent, CancellationToken, Task> handler)
            where TEvent : class
        {
            var subscription = new ManualSubscription(this, typeof(TEvent), (eventData, cancellationToken) => handler((TEvent)eventData, cancellationToken));
            lock (_manualSync)
            {
                if (!_manualSubscriptions.TryGetValue(typeof(TEvent), out var subscriptions))
                {
                    subscriptions = new List<ManualSubscription>();
                    _manualSubscriptions.Add(typeof(TEvent), subscriptions);
                }

                subscriptions.Add(subscription);
            }

            return subscription;
        }

        private void RemoveManualSubscription(Type eventType, ManualSubscription subscription)
        {
            lock (_manualSync)
            {
                if (_manualSubscriptions.TryGetValue(eventType, out var subscriptions))
                {
                    subscriptions.Remove(subscription);
                    if (subscriptions.Count == 0)
                    {
                        _manualSubscriptions.Remove(eventType);
                    }
                }
            }
        }

        private sealed class ManualSubscription : IDisposable
        {
            private readonly LocalEventBus _bus;
            private readonly Type _eventType;
            private int _disposed;

            public ManualSubscription(LocalEventBus bus, Type eventType, EventHandlerInvoker invoker)
            {
                _bus = bus;
                _eventType = eventType;
                Invoker = invoker;
            }

            public EventHandlerInvoker Invoker { get; }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _bus.RemoveManualSubscription(_eventType, this);
            }
        }
    }
}
