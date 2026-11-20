using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.ViewModels;

using Cadoryx.ViewModels.Toolboxes;

public static class ServiceCollectionExtension
{
    public static IServiceCollection AddViewModels(this IServiceCollection services)
    {
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<ModelTreeToolboxViewModel>();
        services.AddTransient<PropertiesToolboxViewModel>();
        services.AddTransient<ReviewToolboxViewModel>();
        services.AddTransient<ModelingToolboxViewModel>();
        services.AddTransient<MessagesToolboxViewModel>();
        services.AddTransient<CommandLineToolboxViewModel>();
        services.AddTransient<AiAssistantToolboxViewModel>();
        return services;
    }

}
