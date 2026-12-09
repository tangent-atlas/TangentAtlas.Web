// <copyright file="HoldingsSettingsTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using TangentAtlas.Web.Ledger;

/// <summary>
/// How the holdings are shown is the person's own setting, kept in the ledger so every device shows the same (founder,
/// December 8): saved as their <c>UserSetting</c> rows, one per name, and read back by any page in the household.
/// </summary>
public class HoldingsSettingsTests(SignedInLedgerSiteFactory factory) : IClassFixture<SignedInLedgerSiteFactory>
{
    private static readonly ClaimsPrincipal Person = new(new ClaimsIdentity(SignedInSiteFactory.Claims, "Test"));
    private static readonly Guid Joe10 = Guid.Parse("4a6f6531-3020-7061-7065-7200000000a2");

    [Fact]
    public async Task ASettingIsThePersonsOwnSavedOnceAndChangedInPlace()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var lease = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (LedgerProjection.FindPortfolio(lease!.View, Joe10) is null)
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The ledger didn't load.");
            await Task.Delay(50, cancellationToken);
        }

        int Writes()
        {
            lock (factory.Ledger.Writes)
            {
                return factory.Ledger.Writes.Count(write => write.Body.Contains("\"UserSetting\"", StringComparison.Ordinal));
            }
        }

        Assert.Null(lease.SettingOf(Joe10, "holdings.view"));
        var before = Writes();

        // Saved as the person's row; then changed in place (an update of the same row).
        await lease.SetSettingAsync(Joe10, "holdings.view", "Details", cancellationToken);
        Assert.Equal("Details", lease.SettingOf(Joe10, "holdings.view"));
        await lease.SetSettingAsync(Joe10, "holdings.view", "List", cancellationToken);
        Assert.Equal("List", lease.SettingOf(Joe10, "holdings.view"));
        lock (factory.Ledger.Writes)
        {
            Assert.Contains("\"action\":\"Update\"", factory.Ledger.Writes[^1].Body, StringComparison.Ordinal);
            Assert.Contains($"\"userId\":\"{StandInLedger.MyUserId}\"", factory.Ledger.Writes[^1].Body, StringComparison.Ordinal);
        }

        // The same value again writes nothing.
        await lease.SetSettingAsync(Joe10, "holdings.view", "List", cancellationToken);
        Assert.Equal(before + 2, Writes());

        // Another device: a new lease for the same person reads it.
        using var other = await factory.Services.GetRequiredService<LiveLedgers>().AcquireAsync(Person, cancellationToken);
        Assert.Equal("List", other!.SettingOf(Joe10, "holdings.view"));
    }
}
