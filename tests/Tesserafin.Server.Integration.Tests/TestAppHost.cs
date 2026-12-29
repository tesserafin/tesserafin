using System.Collections.Generic;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tesserafin.Controller;
using Tesserafin.Database.Implementations;
using Tesserafin.Server.Core;

namespace Tesserafin.Server.Integration.Tests
{
    /// <summary>
    /// Implementation of the abstract <see cref="ApplicationHost" /> class.
    /// </summary>
    public class TestAppHost : CoreAppHost
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TestAppHost" /> class.
        /// </summary>
        /// <param name="applicationPaths">The <see cref="ServerApplicationPaths" /> to be used by the <see cref="CoreAppHost" />.</param>
        /// <param name="loggerFactory">The <see cref="ILoggerFactory" /> to be used by the <see cref="CoreAppHost" />.</param>
        /// <param name="options">The <see cref="StartupOptions" /> to be used by the <see cref="CoreAppHost" />.</param>
        /// <param name="startup">The <see cref="IConfiguration" /> to be used by the <see cref="CoreAppHost" />.</param>
        public TestAppHost(
            IServerApplicationPaths applicationPaths,
            ILoggerFactory loggerFactory,
            IStartupOptions options,
            IConfiguration startup)
            : base(
                applicationPaths,
                loggerFactory,
                options,
                startup)
        {
        }

        /// <inheritdoc />
        protected override void RegisterServices(IServiceCollection serviceCollection)
        {
            base.RegisterServices(serviceCollection);
            serviceCollection.ConfigureDbContext<TesserafinDbContext>(options => options.AddInterceptors(QueryPlanGuard.Plans));
        }

        /// <inheritdoc />
        protected override IEnumerable<Assembly> GetAssembliesWithPartsInternal()
        {
            foreach (var a in base.GetAssembliesWithPartsInternal())
            {
                yield return a;
            }

            yield return typeof(TestAppHost).Assembly;
        }
    }
}
