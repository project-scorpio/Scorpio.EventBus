using System;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Scorpio.EventBus;

using Shouldly;

using Xunit;

namespace Scorpio.EventBus.Tests
{
    public sealed class HandlerLifetimeTests
    {
        [Fact]
        public async Task DefaultRegistration_IsTransient_AndEachCallGetsADisposedScope()
        {
            var state = new LifecycleState();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(state);
                services.AddEventHandler<TestEvent, TransientLifecycleHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();

            await bus.PublishAsync(new TestEvent());
            state.Invoked.Count.ShouldBe(1);
            state.Disposed.ShouldBe(1);

            await bus.PublishAsync(new TestEvent());
            state.Invoked.Count.ShouldBe(2);
            state.Invoked.Distinct().Count().ShouldBe(2);
            state.Disposed.ShouldBe(2);
        }

        [Fact]
        public async Task ScopedRegistration_ResolvesPerHandlerCall_AndDisposesEachScope()
        {
            var state = new LifecycleState();
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddScoped<ScopedMarker>();
                services.AddSingleton(state);
                services.AddEventHandler<TestEvent, ScopedProbeHandlerA>(ServiceLifetime.Scoped);
                services.AddEventHandler<TestEvent, ScopedProbeHandlerB>(ServiceLifetime.Scoped);
            });
            var bus = provider.GetRequiredService<IEventBus>();

            await bus.PublishAsync(new TestEvent());
            state.ScopedObservations.Count.ShouldBe(2);
            state.ScopedObservations.Select(observation => observation.Handler).ShouldBe(new[] { "A", "B" });
            state.ScopedObservations.Select(observation => observation.Token).Distinct().Count().ShouldBe(2);
            state.Disposed.ShouldBe(2);

            await bus.PublishAsync(new TestEvent());
            state.ScopedObservations.Count.ShouldBe(4);
            state.ScopedObservations.Select(observation => observation.Token).Distinct().Count().ShouldBe(4);
            state.Disposed.ShouldBe(4);
        }

        [Fact]
        public async Task SingletonRegistration_UsesOneInstance_AndIsDisposedOnlyWithProvider()
        {
            var state = new LifecycleState();
            var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton(state);
                services.AddEventHandler<TestEvent, SingletonLifecycleHandler>(ServiceLifetime.Singleton);
            });
            try
            {
                var bus = provider.GetRequiredService<IEventBus>();

                await bus.PublishAsync(new TestEvent());
                await bus.PublishAsync(new TestEvent());

                state.Invoked.Count.ShouldBe(2);
                state.Invoked.Distinct().Count().ShouldBe(1);
                state.Disposed.ShouldBe(0);
            }
            finally
            {
                provider.Dispose();
            }

            state.Disposed.ShouldBe(1);
        }

    }
}
