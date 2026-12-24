// <copyright file="LiveLedgerLease.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>A page's hold on the person's live ledger: its view, and a signal when the view changes.</summary>
public sealed class LiveLedgerLease : IDisposable
{
    private readonly LiveLedgers.LiveLedger ledger;
    private readonly Action<LiveLedgers.LiveLedger> release;
    private int disposed;

    internal LiveLedgerLease(LiveLedgers.LiveLedger ledger, Action<LiveLedgers.LiveLedger> release)
    {
        this.ledger = ledger;
        this.release = release;
        ledger.Changed += this.OnChanged;
    }

    /// <summary>Raised, on a thread of the ledger's, when the view or the problem changes.</summary>
    public event Action? Changed;

    /// <summary>Gets the person's accounts as they are now; null if they belong to no tenant.</summary>
    public LedgerView? View => this.ledger.View;

    /// <summary>Gets why the view stopped updating, if it did.</summary>
    public string? Problem => this.ledger.Problem;

    /// <summary>What a new portfolio needs from each of the person's households.</summary>
    public IReadOnlyList<NewPortfolioContext> NewPortfolioContexts() => this.ledger.NewPortfolioContexts();

    /// <summary>The raw market history of some tickers, as the person; see <see cref="LiveLedgers.LiveLedger.GetMarketHistoryAsync"/>.</summary>
    public Task<MarketHistoryAnswer> GetMarketHistoryAsync(Guid tenantId, IReadOnlyList<string> tickers, CancellationToken cancellationToken) => this.ledger.GetMarketHistoryAsync(tenantId, tickers, cancellationToken);

    /// <summary>The ledger's kept rankings, as the person; see <see cref="LiveLedgers.LiveLedger.GetRankingsAsync"/>.</summary>
    public Task<MarketRankingsAnswer> GetRankingsAsync(Guid tenantId, string indexCode, CancellationToken cancellationToken) => this.ledger.GetRankingsAsync(tenantId, indexCode, cancellationToken);

    /// <summary>The indexes the ledger has rankings for, as the person; see <see cref="LiveLedgers.LiveLedger.GetIndexCodesAsync"/>.</summary>
    public Task<IReadOnlyList<string>> GetIndexCodesAsync(Guid tenantId, CancellationToken cancellationToken) => this.ledger.GetIndexCodesAsync(tenantId, cancellationToken);

    /// <summary>A security's fundamentals, as the person; see <see cref="LiveLedgers.LiveLedger.GetFundamentalsAsync"/>.</summary>
    public Task<SecurityFundamentalsAnswer?> GetFundamentalsAsync(Guid tenantId, string ticker, CancellationToken cancellationToken) => this.ledger.GetFundamentalsAsync(tenantId, ticker, cancellationToken);

    /// <summary>Writes a new portfolio as the person; see <see cref="LiveLedgers.LiveLedger.CreatePortfolioAsync"/>.</summary>
    public Task<Guid> CreatePortfolioAsync(NewPortfolioPlan plan, CancellationToken cancellationToken) => this.ledger.CreatePortfolioAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.NewPortfolioContextOf"/>
    public NewPortfolioContext? NewPortfolioContextOf(Guid nodeId) => this.ledger.NewPortfolioContextOf(nodeId);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.OpenBalanceAsync"/>
    public Task<Guid> OpenBalanceAsync(Guid tenantId, NewAccountWrite write, CancellationToken cancellationToken) => this.ledger.OpenBalanceAsync(tenantId, write, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CreateAccountAsync"/>
    public Task<Guid> CreateAccountAsync(NewAccountPlan plan, CancellationToken cancellationToken) => this.ledger.CreateAccountAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.HoldingsEditContextOf"/>
    public HoldingsEditContext? HoldingsEditContextOf(Guid accountId) => this.ledger.HoldingsEditContextOf(accountId);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.EditHoldingsAsync"/>
    public Task EditHoldingsAsync(HoldingsEditPlan plan, CancellationToken cancellationToken) => this.ledger.EditHoldingsAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetBaseCurrencyAsync"/>
    public Task SetBaseCurrencyAsync(Guid portfolioId, string currency, CancellationToken cancellationToken) => this.ledger.SetBaseCurrencyAsync(portfolioId, currency, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.ClearFailedTradesAsync"/>
    public Task ClearFailedTradesAsync(Guid portfolioId, IReadOnlyCollection<Guid> tradeAllocationIds, CancellationToken cancellationToken) =>
        this.ledger.ClearFailedTradesAsync(portfolioId, tradeAllocationIds, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetRestrictedAsync"/>
    public Task SetRestrictedAsync(Guid portfolioId, string scheme, string code, bool restricted, CancellationToken cancellationToken) =>
        this.ledger.SetRestrictedAsync(portfolioId, scheme, code, restricted, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CloseAsync"/>
    public Task CloseAsync(Guid nodeId, CancellationToken cancellationToken) => this.ledger.CloseAsync(nodeId, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.ListedSecuritiesAsync"/>
    public Task<IReadOnlyList<SecurityChoice>> ListedSecuritiesAsync(Guid portfolioId, string? query, IReadOnlyList<string>? codes, string currency, CancellationToken cancellationToken) =>
        this.ledger.ListedSecuritiesAsync(portfolioId, query, codes, currency, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SettingOf"/>
    public string? SettingOf(Guid nodeId, string name) => this.ledger.SettingOf(nodeId, name);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetSettingAsync"/>
    public Task SetSettingAsync(Guid nodeId, string name, string value, CancellationToken cancellationToken) => this.ledger.SetSettingAsync(nodeId, name, value, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetFavoriteAsync"/>
    public Task SetFavoriteAsync(Guid nodeId, bool starred, CancellationToken cancellationToken) => this.ledger.SetFavoriteAsync(nodeId, starred, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CreateChartAsync"/>
    public Task<Guid> CreateChartAsync(NewChartPlan plan, CancellationToken cancellationToken) => this.ledger.CreateChartAsync(plan, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetChartMembersAsync"/>
    public Task SetChartMembersAsync(Guid chartId, IReadOnlyList<Guid> memberIds, CancellationToken cancellationToken) => this.ledger.SetChartMembersAsync(chartId, memberIds, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetFavoriteOrderAsync"/>
    public Task SetFavoriteOrderAsync(IReadOnlyList<Guid> nodeIds, CancellationToken cancellationToken) => this.ledger.SetFavoriteOrderAsync(nodeIds, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetChartPeriodAsync"/>
    public Task SetChartPeriodAsync(Guid chartId, ChartPeriod period, CancellationToken cancellationToken) => this.ledger.SetChartPeriodAsync(chartId, period, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.CommitModelAsync"/>
    public Task CommitModelAsync(Guid portfolioId, IReadOnlyList<SecurityChoice> added, IReadOnlyCollection<string> removed, IReadOnlyDictionary<string, decimal> weights, CancellationToken cancellationToken) =>
        this.ledger.CommitModelAsync(portfolioId, added, removed, weights, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.LatestPriceOf"/>
    public LatestPrice? LatestPriceOf(Guid portfolioId, string ticker, string currency) => this.ledger.LatestPriceOf(portfolioId, ticker, currency);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SecurityChoicesOf"/>
    public IReadOnlyList<SecurityChoice> SecurityChoicesOf(Guid portfolioId, string currency) => this.ledger.SecurityChoicesOf(portfolioId, currency);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetPrimaryAccountAsync"/>
    public Task SetPrimaryAccountAsync(Guid portfolioId, Guid? accountId, CancellationToken cancellationToken) => this.ledger.SetPrimaryAccountAsync(portfolioId, accountId, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetReserveAssetAsync"/>
    public Task SetReserveAssetAsync(Guid portfolioId, Guid? assetId, CancellationToken cancellationToken) => this.ledger.SetReserveAssetAsync(portfolioId, assetId, cancellationToken);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetManagementAsync"/>
    public Task SetManagementAsync(Guid portfolioId, ManagementPlan plan, IReadOnlyList<SecurityChoice> added, IReadOnlyCollection<string> removed, CancellationToken cancellationToken, IReadOnlyDictionary<string, decimal>? weights = null) =>
        this.ledger.SetManagementAsync(portfolioId, plan, added, removed, cancellationToken, weights);

    /// <inheritdoc cref="LiveLedgers.LiveLedger.SetGeneralAsync"/>
    public Task SetGeneralAsync(Guid nodeId, string name, string? description, string? currency, CancellationToken cancellationToken) =>
        this.ledger.SetGeneralAsync(nodeId, name, description, currency, cancellationToken);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) == 0)
        {
            this.ledger.Changed -= this.OnChanged;
            this.release(this.ledger);
        }
    }

    private void OnChanged() => this.Changed?.Invoke();
}
