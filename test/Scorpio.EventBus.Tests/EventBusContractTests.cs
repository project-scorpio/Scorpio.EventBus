using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

namespace Scorpio.EventBus.Tests
{
    public sealed class EventBusContractTests
    {
        [Fact]
        public async Task Publish_NullEvent_Throws_AndEmptyPublicationCompletes()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();

            var exception = Should.Throw<ArgumentNullException>(() => bus.PublishAsync<TestEvent>(null));
            exception.ParamName.ShouldBe("eventData");

            var publication = bus.PublishAsync(new TestEvent());
            publication.IsCompletedSuccessfully.ShouldBeTrue();
            await publication;
        }

        [Fact]
        public void Subscribe_NullHandlers_ThrowArgumentNullException()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();

            Should.Throw<ArgumentNullException>(() => bus.Subscribe<TestEvent>((IEventHandler<TestEvent>)null))
                .ParamName.ShouldBe("handler");
            Should.Throw<ArgumentNullException>(() => bus.Subscribe<TestEvent>((Func<TestEvent, CancellationToken, Task>)null))
                .ParamName.ShouldBe("handler");
        }

        [Fact]
        public async Task ManualSubscriptions_ReceiveSameReference_AndRunInOrder()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var received = new List<TestEvent>();
            var log = new CallLog();
            var handler = new ManualDisposableHandler();
            var eventData = new TestEvent { Name = "order" };

            using var instanceSubscription = bus.Subscribe<TestEvent>(handler);
            using var delegateSubscription = bus.Subscribe<TestEvent>(async (data, cancellationToken) =>
            {
                await Task.Yield();
                received.Add(data);
                log.Calls.Add("delegate");
            });

            await bus.PublishAsync(eventData);

            handler.Calls.ShouldBe(1);
            received.Count.ShouldBe(1);
            received[0].ShouldBeSameAs(eventData);
            log.Calls.ShouldBe(new[] { "delegate" });
        }

        [Fact]
        public async Task ManualUnsubscribe_RemovesOnlyThatSubscription_AndIsIdempotent()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var log = new CallLog();

            var first = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("first");
                return Task.CompletedTask;
            });
            var second = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("second");
                return Task.CompletedTask;
            });
            var third = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("third");
                return Task.CompletedTask;
            });
            var alternateEventCalls = 0;
            using var otherEvent = bus.Subscribe<AlternateEvent>((data, cancellationToken) =>
            {
                alternateEventCalls++;
                return Task.CompletedTask;
            });

            second.Dispose();
            second.Dispose();
            await bus.PublishAsync(new TestEvent());
            log.Calls.ShouldBe(new[] { "first", "third" });
            alternateEventCalls.ShouldBe(0);

            first.Dispose();
            third.Dispose();
            first.Dispose();
            second.Dispose();
            await bus.PublishAsync(new TestEvent());
            log.Calls.ShouldBe(new[] { "first", "third" });

            await bus.PublishAsync(new AlternateEvent());
            alternateEventCalls.ShouldBe(1);
        }

        [Fact]
        public async Task ManualHandlerInstance_IsNotOwnedOrDisposedByBus()
        {
            var handler = new ManualDisposableHandler();
            using (var provider = TestBusFactory.Create())
            {
                var bus = provider.GetRequiredService<IEventBus>();
                var subscription = bus.Subscribe<TestEvent>(handler);
                await bus.PublishAsync(new TestEvent());
                handler.Calls.ShouldBe(1);

                subscription.Dispose();
                subscription.Dispose();
                await bus.PublishAsync(new TestEvent());
                handler.Calls.ShouldBe(1);
                handler.DisposeCount.ShouldBe(0);
            }

            handler.DisposeCount.ShouldBe(0);
            handler.Dispose();
            handler.DisposeCount.ShouldBe(1);
        }

        [Fact]
        public async Task DependencyInjectedHandlers_RunBeforeManualSubscriptions()
        {
            var log = new CallLog();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(log);
                services.AddEventHandler<TestEvent, FirstDiHandler>();
                services.AddEventHandler<TestEvent, SecondDiHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            using var manualOne = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("manual-one");
                return Task.CompletedTask;
            });
            using var manualTwo = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("manual-two");
                return Task.CompletedTask;
            });

            await bus.PublishAsync(new TestEvent());

            log.Calls.ShouldBe(new[] { "di-first", "di-second", "manual-one", "manual-two" });
        }

        [Fact]
        public async Task Dispatch_MatchesExactStaticType_WithoutPolymorphism()
        {
            var log = new CallLog();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(log);
                services.AddEventHandler<BaseEvent, BaseEventHandler>();
                services.AddEventHandler<DerivedBaseEvent, DerivedEventHandler>();
                services.AddEventHandler<object, ObjectEventHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            using var manualBase = bus.Subscribe<BaseEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("manual-base");
                return Task.CompletedTask;
            });

            await bus.PublishAsync(new DerivedBaseEvent());
            log.Calls.ShouldBe(new[] { "derived" });

            log.Calls.Clear();
            BaseEvent asBase = new DerivedBaseEvent();
            await bus.PublishAsync(asBase);
            log.Calls.ShouldBe(new[] { "base", "manual-base" });

            log.Calls.Clear();
            object asObject = new DerivedBaseEvent();
            await bus.PublishAsync(asObject);
            log.Calls.ShouldBe(new[] { "object" });

            log.Calls.Clear();
            BaseEvent plainBase = new BaseEvent();
            await bus.PublishAsync(plainBase);
            log.Calls.ShouldBe(new[] { "base", "manual-base" });
        }

        [Fact]
        public async Task Publication_AwaitsOneHandlerBeforeStartingTheNext()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var firstStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var order = new CallLog();
            var secondStarted = false;

            using var first = bus.Subscribe<TestEvent>(async (data, cancellationToken) =>
            {
                order.Calls.Add("first-start");
                firstStarted.SetResult(true);
                await releaseFirst.Task.ConfigureAwait(false);
                order.Calls.Add("first-end");
            });
            using var second = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                secondStarted = true;
                order.Calls.Add("second");
                return Task.CompletedTask;
            });

            var publication = bus.PublishAsync(new TestEvent());
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            secondStarted.ShouldBeFalse();
            publication.IsCompleted.ShouldBeFalse();
            order.Calls.ShouldBe(new[] { "first-start" });

            releaseFirst.SetResult(true);
            await publication.WaitAsync(TimeSpan.FromSeconds(5));

            secondStarted.ShouldBeTrue();
            order.Calls.ShouldBe(new[] { "first-start", "first-end", "second" });
        }

        [Fact]
        public async Task DiHandlerFailure_FailsFast_WithOriginalException_AndStopsManualHandlers()
        {
            var failure = new HandlerFailure { Exception = new EventBusTestException("di failure") };
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(failure);
                services.AddEventHandler<TestEvent, FaultingDiHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            using var manual = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                failure.Calls.Add("manual-should-not-run");
                return Task.CompletedTask;
            });

            var thrown = await Should.ThrowAsync<EventBusTestException>(() => bus.PublishAsync(new TestEvent()));

            thrown.ShouldBeSameAs(failure.Exception);
            failure.Calls.ShouldBe(new[] { "di-fault" });
        }

        [Fact]
        public async Task AsyncManualHandlerFailure_FailsFast_WithOriginalException_AndStopsLaterHandlers()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var expected = new EventBusTestException("async failure");
            var log = new CallLog();
            using var first = bus.Subscribe<TestEvent>(async (data, cancellationToken) =>
            {
                log.Calls.Add("first");
                await Task.Yield();
                throw expected;
            });
            using var second = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("second");
                return Task.CompletedTask;
            });

            var thrown = await Should.ThrowAsync<EventBusTestException>(() => bus.PublishAsync(new TestEvent()));

            thrown.ShouldBeSameAs(expected);
            log.Calls.ShouldBe(new[] { "first" });
        }

        [Fact]
        public async Task PreCanceledToken_DoesNotCreateHandlerInstances()
        {
            var state = new LifecycleState();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(state);
                services.AddEventHandler<TestEvent, TransientLifecycleHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            var publication = bus.PublishAsync(new TestEvent(), cancellation.Token);

            publication.IsCanceled.ShouldBeTrue();
            await Should.ThrowAsync<OperationCanceledException>(() => publication);
            state.Invoked.ShouldBeEmpty();
            state.Disposed.ShouldBe(0);
        }

        [Fact]
        public async Task CancellationDuringHandler_StopsNextHandler_AndPublishEndsCanceled()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            using var cancellation = new CancellationTokenSource();
            var log = new CallLog();
            var observedToken = default(CancellationToken);

            using var first = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("first");
                observedToken = cancellationToken;
                cancellation.Cancel();
                return Task.CompletedTask;
            });
            using var second = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("second");
                return Task.CompletedTask;
            });

            var publication = bus.PublishAsync(new TestEvent(), cancellation.Token);

            publication.IsCanceled.ShouldBeTrue();
            await Should.ThrowAsync<OperationCanceledException>(() => publication);
            observedToken.ShouldBe(cancellation.Token);
            log.Calls.ShouldBe(new[] { "first" });
        }

        [Fact]
        public async Task CancellationBetweenHandlers_PreventsLaterHandler()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            using var cancellation = new CancellationTokenSource();
            var log = new CallLog();

            using var first = bus.Subscribe<TestEvent>(async (data, cancellationToken) =>
            {
                log.Calls.Add("first");
                cancellation.Cancel();
                await Task.Yield();
            });
            using var second = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("second");
                return Task.CompletedTask;
            });

            var publication = bus.PublishAsync(new TestEvent(), cancellation.Token);

            await Should.ThrowAsync<OperationCanceledException>(() => publication);
            log.Calls.ShouldBe(new[] { "first" });
        }

        [Fact]
        public async Task NestedPublish_IsInlineAndCompletesBeforeOuterContinues()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var log = new CallLog();

            using var outerOne = bus.Subscribe<OuterEvent>(async (data, cancellationToken) =>
            {
                log.Calls.Add("outer-1-start");
                await bus.PublishAsync(new InnerEvent(), cancellationToken);
                log.Calls.Add("outer-1-end");
            });
            using var outerTwo = bus.Subscribe<OuterEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("outer-2");
                return Task.CompletedTask;
            });
            using var inner = bus.Subscribe<InnerEvent>(async (data, cancellationToken) =>
            {
                log.Calls.Add("inner-start");
                await Task.Yield();
                log.Calls.Add("inner-end");
            });

            await bus.PublishAsync(new OuterEvent());

            log.Calls.ShouldBe(new[]
            {
                "outer-1-start",
                "inner-start",
                "inner-end",
                "outer-1-end",
                "outer-2",
            });
        }

        [Fact]
        public async Task SubscriptionAddedDuringPublication_OnlyAffectsSubsequentPublications()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var log = new CallLog();
            IDisposable addedByHandler = null;

            using var first = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("first");
                if (addedByHandler == null)
                {
                    addedByHandler = bus.Subscribe<TestEvent>((innerData, innerToken) =>
                    {
                        log.Calls.Add("added");
                        return Task.CompletedTask;
                    });
                }

                return Task.CompletedTask;
            });

            await bus.PublishAsync(new TestEvent());
            log.Calls.ShouldBe(new[] { "first" });

            await bus.PublishAsync(new TestEvent());
            log.Calls.ShouldBe(new[] { "first", "first", "added" });

            addedByHandler.ShouldNotBeNull();
            addedByHandler.Dispose();
        }

        [Fact]
        public async Task DisposingSubscriptionDuringInFlightPublication_DoesNotChangeItsSnapshot()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var log = new CallLog();

            using var first = bus.Subscribe<TestEvent>(async (data, cancellationToken) =>
            {
                log.Calls.Add("first-start");
                started.TrySetResult(true);
                await release.Task.ConfigureAwait(false);
                log.Calls.Add("first-end");
            });
            var second = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                log.Calls.Add("second");
                return Task.CompletedTask;
            });

            var publication = bus.PublishAsync(new TestEvent());
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            second.Dispose();
            release.SetResult(true);
            await publication.WaitAsync(TimeSpan.FromSeconds(5));

            log.Calls.ShouldBe(new[] { "first-start", "first-end", "second" });
            await bus.PublishAsync(new TestEvent());
            log.Calls.Count(call => call == "second").ShouldBe(1);
        }

        [Fact]
        public async Task HandlerCanUnsubscribeItselfDuringDispatch_WithoutDeadlock()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var calls = 0;
            IDisposable self = null;
            self = bus.Subscribe<TestEvent>((data, cancellationToken) =>
            {
                calls++;
                self.Dispose();
                return Task.CompletedTask;
            });

            await bus.PublishAsync(new TestEvent()).WaitAsync(TimeSpan.FromSeconds(5));
            await bus.PublishAsync(new TestEvent()).WaitAsync(TimeSpan.FromSeconds(5));

            calls.ShouldBe(1);
            self.Dispose();
        }
    }
}
