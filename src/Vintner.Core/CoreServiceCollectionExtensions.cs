using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vintner.Core.Tasks;

namespace Vintner.Core;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddVintnerCore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new TaskQueueOptions());
        services.AddSingleton<TaskQueue>();
        services.AddSingleton<ITaskQueue>(sp => sp.GetRequiredService<TaskQueue>());
        return services;
    }
}
