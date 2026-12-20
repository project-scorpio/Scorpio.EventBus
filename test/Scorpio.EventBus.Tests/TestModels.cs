using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Scorpio.EventBus;

namespace Scorpio.EventBus.Tests
{
    public class TestEvent
    {
        public string Name { get; set; }
    }

    public sealed class DerivedTestEvent : TestEvent
    {
    }

    public class BaseEvent
    {
    }

    public sealed class DerivedBaseEvent : BaseEvent
    {
    }

    public sealed class OuterEvent
    {
    }

    public sealed class InnerEvent
    {
    }

    public sealed class AlternateEvent
    {
    }

    public sealed class EventBusTestException : Exception
    {
        public EventBusTestException(string message)
            : base(message)
        {
        }
    }

    public sealed class CallLog
    {
        public List<string> Calls { get; } = new List<string>();
    }

    public sealed class RecordingDiHandler : IEventHandler<TestEvent>
    {
        private readonly CallLog _log;

        public RecordingDiHandler(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("di-recorder");
            return Task.CompletedTask;
        }
    }

    public sealed class FirstDiHandler : IEventHandler<TestEvent>
    {
        private readonly CallLog _log;

        public FirstDiHandler(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("di-first");
            return Task.CompletedTask;
        }
    }

    public sealed class SecondDiHandler : IEventHandler<TestEvent>
    {
        private readonly CallLog _log;

        public SecondDiHandler(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("di-second");
            return Task.CompletedTask;
        }
    }

    public sealed class BaseEventHandler : IEventHandler<BaseEvent>
    {
        private readonly CallLog _log;

        public BaseEventHandler(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(BaseEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("base");
            return Task.CompletedTask;
        }
    }

    public sealed class DerivedEventHandler : IEventHandler<DerivedBaseEvent>
    {
        private readonly CallLog _log;

        public DerivedEventHandler(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(DerivedBaseEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("derived");
            return Task.CompletedTask;
        }
    }

    public sealed class ObjectEventHandler : IEventHandler<object>
    {
        private readonly CallLog _log;

        public ObjectEventHandler(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(object eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("object");
            return Task.CompletedTask;
        }
    }

    public sealed class HandlerFailure
    {
        public Exception Exception { get; set; }

        public List<string> Calls { get; } = new List<string>();
    }

    public sealed class FaultingDiHandler : IEventHandler<TestEvent>
    {
        private readonly HandlerFailure _failure;

        public FaultingDiHandler(HandlerFailure failure)
        {
            _failure = failure;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _failure.Calls.Add("di-fault");
            throw _failure.Exception;
        }
    }

    public sealed class LifecycleState
    {
        public List<Guid> Invoked { get; } = new List<Guid>();

        public List<(string Handler, Guid Token)> ScopedObservations { get; } = new List<(string Handler, Guid Token)>();

        public int Disposed;

        public void RecordDispose()
        {
            Interlocked.Increment(ref Disposed);
        }
    }

    public abstract class LifecycleHandlerBase : IEventHandler<TestEvent>, IDisposable
    {
        private readonly LifecycleState _state;

        protected LifecycleHandlerBase(LifecycleState state)
        {
            _state = state;
            InstanceId = Guid.NewGuid();
        }

        public Guid InstanceId { get; }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            lock (_state.Invoked)
            {
                _state.Invoked.Add(InstanceId);
            }

            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _state.RecordDispose();
        }
    }

    public sealed class TransientLifecycleHandler : LifecycleHandlerBase
    {
        public TransientLifecycleHandler(LifecycleState state)
            : base(state)
        {
        }
    }

    public sealed class ScopedLifecycleHandler : LifecycleHandlerBase
    {
        public ScopedLifecycleHandler(LifecycleState state)
            : base(state)
        {
        }
    }

    public sealed class SingletonLifecycleHandler : LifecycleHandlerBase
    {
        public SingletonLifecycleHandler(LifecycleState state)
            : base(state)
        {
        }
    }

    public sealed class ScopedMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    public abstract class ScopedProbeHandlerBase : IEventHandler<TestEvent>, IDisposable
    {
        private readonly ScopedMarker _marker;
        private readonly LifecycleState _state;

        protected ScopedProbeHandlerBase(ScopedMarker marker, LifecycleState state)
        {
            _marker = marker;
            _state = state;
        }

        protected abstract string HandlerName { get; }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            lock (_state.ScopedObservations)
            {
                _state.ScopedObservations.Add((HandlerName, _marker.Id));
            }

            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _state.RecordDispose();
        }
    }

    public sealed class ScopedProbeHandlerA : ScopedProbeHandlerBase
    {
        public ScopedProbeHandlerA(ScopedMarker marker, LifecycleState state)
            : base(marker, state)
        {
        }

        protected override string HandlerName => "A";
    }

    public sealed class ScopedProbeHandlerB : ScopedProbeHandlerBase
    {
        public ScopedProbeHandlerB(ScopedMarker marker, LifecycleState state)
            : base(marker, state)
        {
        }

        protected override string HandlerName => "B";
    }

    public sealed class ManualDisposableHandler : IEventHandler<TestEvent>, IDisposable
    {
        public int Calls;

        public int DisposeCount;

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            DisposeCount++;
        }
    }

    public interface IOptionalDependency
    {
    }

    public sealed class RequiredDependency
    {
        public string Tag => "required";
    }

    public sealed class OptionalDependency : IOptionalDependency
    {
    }

    public sealed class MultiDependencyHandler : IEventHandler<TestEvent>
    {
        private readonly CallLog _log;
        private readonly RequiredDependency _required;
        private readonly IOptionalDependency _optional;

        public MultiDependencyHandler(
            CallLog log,
            RequiredDependency required,
            IOptionalDependency optional = null)
        {
            _log = log;
            _required = required;
            _optional = optional;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add($"{_required.Tag}:{(_optional == null ? "default" : "provided")}");
            return Task.CompletedTask;
        }
    }

    public sealed class RecordingServiceA : IEventHandler<TestEvent>
    {
        private readonly CallLog _log;

        public RecordingServiceA(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("A");
            return Task.CompletedTask;
        }
    }

    public sealed class RecordingServiceB : IEventHandler<TestEvent>
    {
        private readonly CallLog _log;

        public RecordingServiceB(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("B");
            return Task.CompletedTask;
        }
    }

    public sealed class DualEventHandler : IEventHandler<OuterEvent>, IEventHandler<InnerEvent>
    {
        private readonly CallLog _log;

        public DualEventHandler(CallLog log)
        {
            _log = log;
        }

        public Task HandleAsync(OuterEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("dual:outer");
            return Task.CompletedTask;
        }

        public Task HandleAsync(InnerEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("dual:inner");
            return Task.CompletedTask;
        }
    }

    public sealed class ConcurrentCountingHandler : IEventHandler<TestEvent>
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            return Task.CompletedTask;
        }
    }

    public sealed class ConcurrentTransientState
    {
        public ConcurrentBag<Guid> InstanceIds { get; } = new ConcurrentBag<Guid>();

        public int Disposed;
    }

    public sealed class ConcurrentTransientHandler : IEventHandler<TestEvent>, IDisposable
    {
        private readonly ConcurrentTransientState _state;

        public ConcurrentTransientHandler(ConcurrentTransientState state)
        {
            _state = state;
            _state.InstanceIds.Add(Guid.NewGuid());
        }

        public async Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
        }

        public void Dispose()
        {
            Interlocked.Increment(ref _state.Disposed);
        }
    }

    public sealed class AsyncHandlerState
    {
        public TaskCompletionSource<bool> Started { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Release { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Disposed;
    }

    public sealed class AwaitingDisposableHandler : IEventHandler<TestEvent>, IDisposable
    {
        private readonly AsyncHandlerState _state;

        public AwaitingDisposableHandler(AsyncHandlerState state)
        {
            _state = state;
        }

        public async Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _state.Started.TrySetResult(true);
            await _state.Release.Task.ConfigureAwait(false);
        }

        public void Dispose()
        {
            Interlocked.Increment(ref _state.Disposed);
        }
    }

    public sealed class DisposalCounter
    {
        public int Count;

        public void Increment()
        {
            Interlocked.Increment(ref Count);
        }
    }

    public sealed class TrackedDependency : IDisposable
    {
        private readonly DisposalCounter _counter;

        public TrackedDependency(DisposalCounter counter)
        {
            _counter = counter;
        }

        public void Dispose()
        {
            _counter.Increment();
        }
    }

    public sealed class ConstructorFailingHandler : IEventHandler<TestEvent>
    {
        public ConstructorFailingHandler(TrackedDependency dependency)
        {
            throw new EventBusTestException("constructor failure");
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    public sealed class DisposeFailingHandler : IEventHandler<TestEvent>, IDisposable
    {
        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            throw new EventBusTestException("scope dispose failure");
        }
    }

    public sealed class NullTaskDiHandler : IEventHandler<TestEvent>, IDisposable
    {
        private readonly AsyncHandlerState _state;

        public NullTaskDiHandler(AsyncHandlerState state)
        {
            _state = state;
        }

        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            return null;
        }

        public void Dispose()
        {
            Interlocked.Increment(ref _state.Disposed);
        }
    }

    public sealed class NullTaskManualHandler : IEventHandler<TestEvent>
    {
        public Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            return null;
        }
    }

    public sealed class AsyncFaultingDisposableHandler : IEventHandler<TestEvent>, IDisposable
    {
        private readonly CallLog _log;

        public AsyncFaultingDisposableHandler(CallLog log)
        {
            _log = log;
        }

        public async Task HandleAsync(TestEvent eventData, CancellationToken cancellationToken = default)
        {
            _log.Calls.Add("async-fault-start");
            await Task.Yield();
            _log.Calls.Add("async-fault-throw");
            throw new EventBusTestException("async handler failure");
        }

        public void Dispose()
        {
            _log.Calls.Add("async-fault-disposed");
        }
    }

    internal static class TestBusFactory
    {
        public static ServiceProvider Create(Action<IServiceCollection> configure = null)
        {
            var services = new ServiceCollection();
            services.AddScorpioEventBus();
            configure?.Invoke(services);
            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }
    }
}
