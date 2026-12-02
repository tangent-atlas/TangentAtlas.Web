// <copyright file="TestLogging.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// The test sites' logging, without Windows' event log: IdentityModel keeps the first site's logger in a static, so a test
/// that validates a token after that site has shut down writes to its disposed event log and fails ("Cannot access a
/// disposed object. Object name: 'EventLogInternal'"), on Windows only.  The console still shows everything.
/// </summary>
internal static class TestLogging
{
    public static void WithoutEventLog(IWebHostBuilder builder) =>
        builder.ConfigureLogging(logging =>
        {
            foreach (var provider in logging.Services.Where(service => service.ServiceType == typeof(ILoggerProvider) && service.ImplementationType?.Name == "EventLogLoggerProvider").ToArray())
            {
                logging.Services.Remove(provider);
            }
        });
}
