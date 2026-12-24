// <copyright file="ConciergeOptions.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Concierge;

/// <summary>
/// The concierge's settings.  Without a key there is no concierge: no button, no panel, and nothing is sent anywhere.
/// </summary>
public sealed class ConciergeOptions
{
    /// <summary>The configuration section they are read from.</summary>
    public const string SectionName = "Concierge";

    /// <summary>Gets or sets the Anthropic API key: a secret, from Key Vault in Azure, never in a file of the repository.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Gets or sets how many messages one person can send in a day.</summary>
    public int PersonDailyLimit { get; set; } = 50;

    /// <summary>Gets or sets how many messages everyone together can send in a day: anyone can sign up, and each one costs.</summary>
    public int SiteDailyLimit { get; set; } = 500;

    /// <summary>Gets a value indicating whether the concierge is on.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(this.ApiKey) && !this.ApiKey.StartsWith('@');   // "@Microsoft.KeyVault(…)": App Service couldn't read the key
}
