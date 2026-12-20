using System;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Scorpio.EventBus;

using Shouldly;

using Xunit;

namespace Scorpio.EventBus.Tests
{
    public sealed class DependencyInjectionTests
    {
        [Fact]
        public void AddScorpioEventBus_NullServices_ThrowsArgumentNullException()
        {
            IServiceCollection services = null;

            Should.Throw<ArgumentNullException>(() => services.AddScorpioEventBus())
                .ParamName.ShouldBe("services");
        }

        [Fact]
        public void AddEventHandler_NullServices_ThrowsArgumentNullException()
        {
            IServiceCollection services = null;

            Should.Throw<ArgumentNullException>(() => services.AddEventHandler<TestEvent, RecordingDiHandler>())
                .ParamName.ShouldBe("services");
        }

        [Fact]
        public void AddEventHandler_UnsupportedLifetime_ThrowsArgumentOutOfRangeException()
        {
            var services = new ServiceCollection();

            var exception = Should.Throw<ArgumentOutOfRangeException>(
                () => services.AddEventHandler<TestEvent, RecordingDiHandler>((ServiceLifetime)999));

            exception.ParamName.ShouldBe("lifetime");
        }

        [Fact]
        public void AddScorpioEventBus_IsIdempotent_AndPreservesCustomRegistration()
        {
            var services = new ServiceCollection();
            services.AddScorpioEventBus();
            var returned = services.AddScorpioEventBus();

            returned.ShouldBeSameAs(services);
            services.Count(descriptor => descriptor.ServiceType == typeof(IEventBus)).ShouldBe(1);

            using (var provider = services.BuildServiceProvider())
            {
                var first = provider.GetRequiredService<IEventBus>();
                var second = provider.GetRequiredService<IEventBus>();
                first.ShouldBeSameAs(second);
                first.GetType().Name.ShouldBe("LocalEventBus");
            }

            var customServices = new ServiceCollection();
            var custom = new RecordingEventBus();
            customServices.AddSingleton<IEventBus>(custom);
            customServices.AddScorpioEventBus();

            using (var provider = customServices.BuildServiceProvider())
            {
                provider.GetRequiredService<IEventBus>().ShouldBeSameAs(custom);
            }
        }

        [Fact]
        public async Task RepeatedHandlerRegistration_RunsEachRegistrationInOrder()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton<CallLog>();
                services.AddEventHandler<TestEvent, RecordingDiHandler>();
                services.AddEventHandler<TestEvent, RecordingDiHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var log = provider.GetRequiredService<CallLog>();

            await bus.PublishAsync(new TestEvent());

            log.Calls.ShouldBe(new[] { "di-recorder", "di-recorder" });
        }

        [Fact]
        public async Task HandlerWithMissingOptionalDependency_UsesDefaultParameterValue()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton<CallLog>();
                services.AddSingleton<RequiredDependency>();
                services.AddEventHandler<TestEvent, MultiDependencyHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var log = provider.GetRequiredService<CallLog>();

            await bus.PublishAsync(new TestEvent());

            log.Calls.ShouldBe(new[] { "required:default" });
        }

        [Fact]
        public async Task HandlerWithOptionalDependency_WhenRegistered_ReceivesIt()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton<CallLog>();
                services.AddSingleton<RequiredDependency>();
                services.AddSingleton<IOptionalDependency, OptionalDependency>();
                services.AddEventHandler<TestEvent, MultiDependencyHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var log = provider.GetRequiredService<CallLog>();

            await bus.PublishAsync(new TestEvent());

            log.Calls.ShouldBe(new[] { "required:provided" });
        }

        [Fact]
        public async Task AsyncDiHandlerFailure_PropagatesOriginalException_AndReleasesItsScope()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton<CallLog>();
                services.AddEventHandler<TestEvent, AsyncFaultingDisposableHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var log = provider.GetRequiredService<CallLog>();

            var exception = await Should.ThrowAsync<EventBusTestException>(() => bus.PublishAsync(new TestEvent()));

            exception.Message.ShouldBe("async handler failure");
            log.Calls.ShouldBe(new[] { "async-fault-start", "async-fault-throw", "async-fault-disposed" });
        }

        [Fact]
        public async Task DiHandler_RunsBeforeManualAndReceivesCancellationToken()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton<CallLog>();
                services.AddEventHandler<TestEvent, RecordingDiHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var log = provider.GetRequiredService<CallLog>();
            using var cancellation = new System.Threading.CancellationTokenSource();
            var manualToken = default(System.Threading.CancellationToken);
            using var manual = bus.Subscribe<TestEvent>((data, token) =>
            {
                manualToken = token;
                log.Calls.Add("manual");
                return Task.CompletedTask;
            });

            await bus.PublishAsync(new TestEvent(), cancellation.Token);

            log.Calls.ShouldBe(new[] { "di-recorder", "manual" });
            manualToken.ShouldBe(cancellation.Token);
        }

        [Fact]
        public async Task EventBusModule_Bootstrapper_ResolvesTheBus_AndRunsExplicitlyRegisteredHandlers()
        {
            var log = new CallLog();
            using var bootstrapper = Bootstrapper.Create<EventBusModule>(options =>
                options.ConfigureServices(context =>
                {
                    // Explicit registration together with the module must still produce one bus.
                    context.Services.AddScorpioEventBus();
                    context.Services.AddSingleton(log);
                    context.Services.AddEventHandler<TestEvent, RecordingDiHandler>();
                }));

            var bus = bootstrapper.ServiceProvider.GetService<IEventBus>();

            bus.ShouldNotBeNull();
            bus.ShouldBeSameAs(bootstrapper.ServiceProvider.GetRequiredService<IEventBus>());
            await bus.PublishAsync(new TestEvent());
            log.Calls.ShouldBe(new[] { "di-recorder" });
        }

        [Fact]
        public async Task DirectInterfaceRegistration_IsNotAutomaticallyDiscovered()
        {
            using var provider = TestBusFactory.Create(services =>
            {
                services.AddSingleton<CallLog>();
                services.AddTransient<IEventHandler<TestEvent>, RecordingDiHandler>();
            });
            var bus = provider.GetRequiredService<IEventBus>();
            var log = provider.GetRequiredService<CallLog>();

            await bus.PublishAsync(new TestEvent());

            log.Calls.ShouldBeEmpty();
        }

        [Fact]
        public void ResolvingBus_WithoutEventBusRegistration_FailsThroughDependencyInjection()
        {
            using var provider = new ServiceCollection().BuildServiceProvider();

            Should.Throw<InvalidOperationException>(() => provider.GetRequiredService<IEventBus>());
        }

        private sealed class RecordingEventBus : IEventBus
        {
            public Task PublishAsync<TEvent>(TEvent eventData, System.Threading.CancellationToken cancellationToken = default)
                where TEvent : class
            {
                return Task.CompletedTask;
            }

            public IDisposable Subscribe<TEvent>(IEventHandler<TEvent> handler)
                where TEvent : class
            {
                return new NoopDisposable();
            }

            public IDisposable Subscribe<TEvent>(Func<TEvent, System.Threading.CancellationToken, Task> handler)
                where TEvent : class
            {
                return new NoopDisposable();
            }
        }

        private sealed class NoopDisposable : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
