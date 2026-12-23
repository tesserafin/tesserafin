using Microsoft.Extensions.DependencyInjection;

namespace Tesserafin.Server.ServerSetupApp;

internal static class StartupLoggerExtensions
{
    public static IServiceCollection RegisterStartupLogger(this IServiceCollection services)
    {
        return services
            .AddTransient<IStartupLogger, StartupLogger<Startup>>()
            .AddTransient(typeof(IStartupLogger<>), typeof(StartupLogger<>));
    }
}
