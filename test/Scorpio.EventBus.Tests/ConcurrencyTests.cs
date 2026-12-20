using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

namespace Scorpio.EventBus.Tests
{
    public sealed class ConcurrencyTests
    {
        [Fact]
        public async Task ConcurrentPublishes_AllReachSingletonHandler()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddEventHandler<TestEvent, ConcurrentCountingHandler>(ServiceLifetime.Singleton);
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var handler = provider.GetRequiredService<ConcurrentCountingHandler>();
            const int publisherCount = 8;
            const int publishesPerPublisher = 100;

            var publishers = new Task[publisherCount];
            for (var publisherIndex = 0; publisherIndex < publishers.Length; publisherIndex++)
            {
                publishers[publisherIndex] = Task.Run(async () =>
                {
                    for (var publishIndex = 0; publishIndex < publishesPerPublisher; publishIndex++)
                    {
                        await bus.PublishAsync(new TestEvent());
                    }
                });
            }

            await Task.WhenAll(publishers).WaitAsync(TimeSpan.FromSeconds(20));

            handler.Count.ShouldBe(publisherCount * publishesPerPublisher);
        }

        [Fact]
        public async Task ConcurrentPublishes_UseDistinctTransientInstances_AndDisposeAllOfThem()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton<ConcurrentTransientState>();
                services.AddEventHandler<TestEvent, ConcurrentTransientHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var state = provider.GetRequiredService<ConcurrentTransientState>();
            const int publisherCount = 8;
            const int publishesPerPublisher = 25;

            var publishers = new Task[publisherCount];
            for (var publisherIndex = 0; publisherIndex < publishers.Length; publisherIndex++)
            {
                publishers[publisherIndex] = Task.Run(async () =>
                {
                    for (var publishIndex = 0; publishIndex < publishesPerPublisher; publishIndex++)
                    {
                        await bus.PublishAsync(new TestEvent());
                    }
                });
            }

            await Task.WhenAll(publishers).WaitAsync(TimeSpan.FromSeconds(20));

            const int expectedInvocations = publisherCount * publishesPerPublisher;
            state.InstanceIds.Count.ShouldBe(expectedInvocations);
            state.InstanceIds.Distinct().Count().ShouldBe(expectedInvocations);
            Volatile.Read(ref state.Disposed).ShouldBe(expectedInvocations);
        }

        [Fact]
        public async Task ConcurrentSubscribeDisposeAndPublish_RemainsConsistent()
        {
            using var provider = TestBusFactory.Create();
            var bus = provider.GetRequiredService<IEventBus>();
            var calls = 0;
            var sentinel = bus.Subscribe<TestEvent>((data, token) =>
            {
                Interlocked.Increment(ref calls);
                return Task.CompletedTask;
            });
            const int workerCount = 4;
            const int iterations = 150;
            var tasks = new Task[workerCount * 2];

            for (var workerIndex = 0; workerIndex < workerCount; workerIndex++)
            {
                tasks[workerIndex] = Task.Run(async () =>
                {
                    for (var index = 0; index < iterations; index++)
                    {
                        await bus.PublishAsync(new TestEvent());
                    }
                });
                tasks[workerCount + workerIndex] = Task.Run(async () =>
                {
                    for (var index = 0; index < iterations; index++)
                    {
                        var subscription = bus.Subscribe<TestEvent>((data, token) =>
                        {
                            Interlocked.Increment(ref calls);
                            return Task.CompletedTask;
                        });

                        if ((index & 1) == 0)
                        {
                            subscription.Dispose();
                        }
                        else
                        {
                            await Task.Yield();
                            subscription.Dispose();
                        }
                    }
                });
            }

            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));
            Volatile.Read(ref calls).ShouldBeGreaterThan(0);
            sentinel.Dispose();

            var callsAfterSubscriptionCleanup = Volatile.Read(ref calls);
            await bus.PublishAsync(new TestEvent());
            await bus.PublishAsync(new TestEvent());

            Volatile.Read(ref calls).ShouldBe(callsAfterSubscriptionCleanup);
        }
    }
}
