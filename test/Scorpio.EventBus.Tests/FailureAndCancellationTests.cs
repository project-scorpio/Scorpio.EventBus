using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Scorpio.EventBus;

using Shouldly;

using Xunit;

namespace Scorpio.EventBus.Tests
{
    public sealed class FailureAndCancellationTests
    {
        [Fact]
        public async Task HandlerIgnoringCancellation_KeepsPublishWaiting_ThenPublishEndsCanceled()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            using var cancellation = new CancellationTokenSource();
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var subscription = bus.Subscribe<TestEvent>(async (data, token) =>
            {
                started.TrySetResult(true);
                await release.Task.ConfigureAwait(false);
            });

            var publication = bus.PublishAsync(new TestEvent(), cancellation.Token);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();

            publication.IsCompleted.ShouldBeFalse();
            release.TrySetResult(true);

            await Should.ThrowAsync<OperationCanceledException>(
                () => publication.WaitAsync(TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public async Task HandlerThrownOperationCanceledException_RemainsCanceledAndStopsFollowingHandlers()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            using var cancellation = new CancellationTokenSource();
            var expected = new OperationCanceledException("handler canceled", cancellation.Token);
            var calls = 0;
            using var first = bus.Subscribe<TestEvent>((data, token) => throw expected);
            using var second = bus.Subscribe<TestEvent>((data, token) =>
            {
                calls++;
                return Task.CompletedTask;
            });

            var thrown = await Should.ThrowAsync<OperationCanceledException>(
                () => bus.PublishAsync(new TestEvent(), cancellation.Token));

            thrown.CancellationToken.ShouldBe(expected.CancellationToken);
            calls.ShouldBe(0);
        }

        [Fact]
        public async Task CancellationDuringAwaitingDiHandler_DisposesScopeAndEndsCanceled()
        {
            var state = new AsyncHandlerState();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(state);
                services.AddEventHandler<TestEvent, AwaitingDisposableHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            using var cancellation = new CancellationTokenSource();

            var publication = bus.PublishAsync(new TestEvent(), cancellation.Token);
            await state.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();

            publication.IsCompleted.ShouldBeFalse();
            state.Disposed.ShouldBe(0);
            state.Release.TrySetResult(true);

            await Should.ThrowAsync<OperationCanceledException>(
                () => publication.WaitAsync(TimeSpan.FromSeconds(5)));
            state.Disposed.ShouldBe(1);
        }

        [Fact]
        public async Task HandlerConstructorFailure_DisposesAlreadyResolvedScopeDependency()
        {
            var counter = new DisposalCounter();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(counter);
                services.AddTransient<TrackedDependency>();
                services.AddEventHandler<TestEvent, ConstructorFailingHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();

            var exception = await Should.ThrowAsync<EventBusTestException>(() => bus.PublishAsync(new TestEvent()));

            exception.Message.ShouldBe("constructor failure");
            Volatile.Read(ref counter.Count).ShouldBe(1);
        }

        [Fact]
        public async Task ScopeDisposalFailure_IsPropagatedToPublisher()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddEventHandler<TestEvent, DisposeFailingHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();

            var exception = await Should.ThrowAsync<EventBusTestException>(() => bus.PublishAsync(new TestEvent()));

            exception.Message.ShouldBe("scope dispose failure");
        }

        [Fact]
        public async Task DiHandlerReturningNullTask_ThrowsInvalidOperationException_AndDisposesScope()
        {
            var state = new AsyncHandlerState();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(state);
                services.AddEventHandler<TestEvent, NullTaskDiHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();

            var exception = await Should.ThrowAsync<InvalidOperationException>(() => bus.PublishAsync(new TestEvent()));

            exception.Message.ShouldContain("NullTaskDiHandler");
            exception.Message.ShouldContain("returned a null Task");
            state.Disposed.ShouldBe(1);
        }

        [Fact]
        public async Task ManualHandlerReturningNullTask_ThrowsInvalidOperationException_AndStopsFollowingHandlers()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var followingCalls = 0;
            using var nullTask = bus.Subscribe<TestEvent>(new NullTaskManualHandler());
            using var following = bus.Subscribe<TestEvent>((data, token) =>
            {
                followingCalls++;
                return Task.CompletedTask;
            });

            var exception = await Should.ThrowAsync<InvalidOperationException>(() => bus.PublishAsync(new TestEvent()));

            exception.Message.ShouldContain(nameof(NullTaskManualHandler));
            exception.Message.ShouldContain("returned a null Task");
            followingCalls.ShouldBe(0);
        }

        [Fact]
        public async Task DelegateReturningNullTask_ThrowsInvalidOperationException_AndStopsFollowingHandlers()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var followingCalls = 0;
            using var nullTask = bus.Subscribe<TestEvent>((Func<TestEvent, CancellationToken, Task>)((data, token) => null));
            using var following = bus.Subscribe<TestEvent>((data, token) =>
            {
                followingCalls++;
                return Task.CompletedTask;
            });

            var exception = await Should.ThrowAsync<InvalidOperationException>(() => bus.PublishAsync(new TestEvent()));

            exception.Message.ShouldContain("delegate");
            exception.Message.ShouldContain("returned a null Task");
            followingCalls.ShouldBe(0);
        }
    }
}
