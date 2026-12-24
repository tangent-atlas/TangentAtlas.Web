// <copyright file="ConciergeSetup.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Concierge;

using Anthropic;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>Adds the concierge to the site.</summary>
public static class ConciergeSetup
{
    public static IServiceCollection AddConcierge(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(ConciergeOptions.SectionName).Get<ConciergeOptions>() ?? new();
        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        if (options.IsConfigured)
        {
            services.AddSingleton(new AnthropicClient { ApiKey = options.ApiKey, Timeout = TimeSpan.FromMinutes(1) });
            services.AddSingleton<ConciergeAllowance>();
            services.AddScoped<ConciergeChat>();   // the conversation, per connection: gone when the tab closes
        }

        return services;
    }
}
