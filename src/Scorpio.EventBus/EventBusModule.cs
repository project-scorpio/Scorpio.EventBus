using Microsoft.Extensions.DependencyInjection;

using Scorpio.Modularity;

namespace Scorpio.EventBus
{
    /// <summary>
    /// Registers the in-process <see cref="IEventBus"/> singleton with Scorpio.
    /// Handlers must be registered explicitly with <c>AddEventHandler</c> or subscribed directly.
    /// </summary>
    public sealed class EventBusModule : ScorpioModule
    {
        /// <summary>
        /// Adds the event bus singleton to the module's service collection.
        /// Calling this together with <c>AddScorpioEventBus</c> does not create multiple buses.
        /// </summary>
        /// <param name="context">The service configuration context.</param>
        public override void ConfigureServices(ConfigureServicesContext context)
        {
            context.Services.AddScorpioEventBus();
        }
    }
}
