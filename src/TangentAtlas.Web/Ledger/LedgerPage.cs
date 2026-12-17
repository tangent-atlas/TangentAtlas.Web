// <copyright file="LedgerPage.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Identity.Web;
using TangentAtlas.Web.Identity;

/// <summary>
/// A signed-in page, or the live part of one, that shows the person's accounts: it leases their live ledger, shows its
/// view, and (when it runs interactively) re-renders each time the ledger syncs a change.  It signs the person in again
/// once if the site has lost their token (after a restart), and says so if the ledger can't be read.  Without the ledger's
/// settings it shows only what every signed-in page shows.
/// </summary>
public abstract class LedgerPage : ComponentBase, IDisposable
{
    protected static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    protected static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    private LiveLedgerLease? lease;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    protected SignedInPerson? Person { get; private set; }

    /// <summary>Gets the person's tenants as the ledger shows them; null without a ledger, or if they belong to none.</summary>
    protected LedgerView? Ledger { get; private set; }

    /// <summary>Gets why the ledger couldn't be read, or stopped updating, if it did.</summary>
    protected string? LedgerProblem { get; private set; }

    protected IReadOnlyList<AccountView> LedgerAccounts => this.Ledger?.Accounts ?? [];

    /// <summary>Gets the page's hold on the person's live ledger, for writing to it; null without one.</summary>
    protected LiveLedgerLease? Lease => this.lease;

    /// <summary>Gets when the latest price the values use is from.</summary>
    protected string Updated => this.Ledger?.AsOf is { } asOf ? $"Updated {TimeZoneInfo.ConvertTime(asOf, NewYork).ToString("MMMM d, h:mm tt", English)} New York time." : string.Empty;

    /// <summary>
    /// Gets when the prices shown are from, said quietly by a holdings table (founder, December 17: prices change without a
    /// flash, so the time is what says they are current): "Prices as of 3:41 PM ET", with the day when it isn't today in New
    /// York.  Empty with no prices.
    /// </summary>
    protected string PricesAsOf => this.Ledger?.AsOf is { } asOf ? PricesAsOfText(asOf, DateTimeOffset.UtcNow) : string.Empty;

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationState { get; set; }

    [SupplyParameterFromQuery(Name = "signedIn")]
    private string? SignedIn { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = default!;

    public void Dispose()
    {
        this.OnDisposing();
        if (this.lease is not null)
        {
            this.lease.Changed -= this.OnLedgerChanged;
            this.lease.Dispose();
            this.lease = null;
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>An amount in a currency: "$1,006,500" in dollars or Play Money, "1,006,500 EUR" in any other; a dash for none.</summary>
    protected static string Money(decimal? value, string currency, int places = 0) => Currencies.Format(value, currency, places);

    /// <summary>"Prices as of 3:41 PM ET" for a time today in New York; "Prices as of November 13, 4:35 PM ET" for another day.</summary>
    /// <param name="asOf">When the latest price is from.</param>
    /// <param name="now">The time now, which decides whether the day is said.</param>
    /// <returns>The words.</returns>
    protected static string PricesAsOfText(DateTimeOffset asOf, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(asOf, NewYork);
        var day = local.Date == TimeZoneInfo.ConvertTime(now, NewYork).Date ? string.Empty : local.ToString("MMMM d, ", English);
        return $"Prices as of {day}{local.ToString("h:mm tt", English)} ET";
    }

    protected static string Percent(decimal? value) => value is { } number ? number.ToString("P2", English) : "—";

    protected static string Number(decimal? value) => value is { } number ? number.ToString("0.00", English) : "—";

    protected override async Task OnInitializedAsync()
    {
        if (this.AuthenticationState is null)
        {
            return;
        }

        var user = (await this.AuthenticationState).User;
        this.Person = SignedInPerson.From(user);
        if (this.Services.GetService(typeof(LiveLedgers)) is not LiveLedgers ledgers)
        {
            return;   // the site isn't connected to a ledger
        }

        try
        {
            // At once when the person's ledger is already live (another page of theirs, or this page's prerendering).
            this.lease = await ledgers.AcquireAsync(user, CancellationToken.None);
        }
        catch (Exception exception) when (exception is MicrosoftIdentityWebChallengeUserException or Microsoft.Identity.Client.MsalUiRequiredException)
        {
            // The site no longer holds the person's ledger token (it restarted): sign in again, silently while their session
            // at the identity provider lasts.  Once only, so a lasting failure is shown rather than looping.
            if (this.SignedIn is null)
            {
                var path = "/" + this.Navigation.ToBaseRelativePath(this.Navigation.Uri).Split('?')[0];
                this.Navigation.NavigateTo($"/account/signin?returnUrl={Uri.EscapeDataString(path + "?signedIn=1")}", forceLoad: true);
                return;
            }

            this.LedgerProblem = "Your sign-in couldn't be used to read your accounts. Sign out and in again.";
            return;
        }
        catch (LedgerUnavailableException exception)
        {
            this.LedgerProblem = exception.Message;
            return;
        }

        if (this.lease is null)
        {
            return;
        }

        this.Ledger = this.lease.View;
        this.LedgerProblem = this.lease.Problem;
        if (this.RendererInfo.IsInteractive)
        {
            this.lease.Changed += this.OnLedgerChanged;
        }
    }

    /// <summary>What a page lets go of when it closes, besides the ledger.</summary>
    protected virtual void OnDisposing()
    {
    }

    private void OnLedgerChanged() => _ = this.InvokeAsync(() =>
    {
        if (this.lease is { } current)
        {
            this.Ledger = current.View;
            this.LedgerProblem = current.Problem;
            this.StateHasChanged();
        }
    });
}
