using AtlasLedger.Model;

namespace TangentAtlas.Web.Ledger;

/// <summary>A holding, named and valued.</summary>
/// <param name="Name">What the page calls it: its ticker, or its currency's code ("USD").</param>
/// <param name="Symbol">Its ticker or currency code, which also names its picture.</param>
/// <param name="FullName">Its full name, when the ledger has one.</param>
/// <param name="Price">Its price, in its own currency (<paramref name="SecurityCurrency"/>).</param>
/// <param name="MarketValue">Its value in the currency the page is shown in, at the latest published rate: zero at a rate of
/// zero (Play Money in dollars), null without a price or a rate.</param>
/// <param name="SecurityCurrency">The security's currency: part of its name (PMD|SPY and USD|SPY are two lines).  A column
/// the page keeps hidden for now.</param>
/// <param name="Rate">The rate its value was converted at (1 in its own currency); null when there is none.</param>
/// <param name="Kind">Its asset class, from the ledger's kind of asset; when not given, cash or stocks.</param>
public sealed record HoldingView(string Name, string Symbol, string? FullName, decimal Quantity, decimal? Price, decimal? MarketValue, decimal? Weight, decimal? TargetWeight, bool IsCash, string SecurityCurrency = Currencies.Dollar, decimal? Rate = 1m, AssetClass? Kind = null)
{
    /// <summary>Its asset class: the dashboard's bar and the portfolio page's tiles group by it.</summary>
    public AssetClass Class => Kind ?? (IsCash ? AssetClass.Cash : AssetClass.Stocks);
}

/// <summary>One line of a model (<c>model-lines-design.md</c>): a security, or a currency's own line, and its weight.</summary>
/// <param name="AssetId">The security (or the currency's cash) it names.</param>
/// <param name="Fraction">Its weight, a fraction of what the portfolio holds in the security's currency; null for a line in
/// the model with no weight yet (held as it is, neither bought nor sold); for a currency's line, the cash it keeps at least.</param>
/// <param name="RowVersion">The weight row's version, for changing it.</param>
public sealed record ModelLineView(string Symbol, string SecurityCurrency, AssetClass Class, decimal? Fraction, Guid AssetId = default, long RowVersion = 0);

/// <summary>The model that governs a portfolio, as the "Managed as" pane shows it.</summary>
/// <param name="Kind">What it holds: fixed weights, an index of the largest companies, or a list.</param>
/// <param name="CashRule">How much of it is cash: none, a fixed amount, or what a volatility target leaves.</param>
/// <param name="VolatilityTarget">Its volatility target, a fraction a year, under that rule.</param>
/// <param name="Companies">How many companies an index model holds.</param>
/// <param name="Lines">Its fixed weights, largest first.</param>
/// <param name="IsInherited">Whether it is a parent portfolio's.</param>
/// <param name="ModelId">The model.</param>
/// <param name="Thermostats">Its thermostat in each currency, as the ledger last measured it (a volatility target only).</param>
public sealed record ModelView(string Name, ModelKind Kind, CashRule CashRule, decimal? VolatilityTarget, int? Companies, IReadOnlyList<ModelLineView> Lines, bool IsInherited, Guid ModelId = default, IReadOnlyList<ThermostatView>? Thermostats = null)
{
    /// <summary>The share its weights apply to in a currency: the thermostat's invested share, or all of it with no target.</summary>
    public decimal? ShareIn(string currency) =>
        CashRule != CashRule.VolatilityTarget ? 1m : (Thermostats ?? []).FirstOrDefault(thermostat => thermostat.Currency == currency)?.InvestedShare;

    /// <summary>
    /// Whether Commit Changes can save what the page adds and removes: the portfolio's own model of fixed weights.  A parent's
    /// model is changed on the parent's page; a personal index's companies come from its ranking (a company is restricted, not
    /// removed).
    /// </summary>
    public bool TakesLines => !IsInherited && Kind == ModelKind.FixedWeights;
}

/// <summary>An account at one close.</summary>
public sealed record DayView(DateOnly Date, decimal? Value, decimal Flow, decimal? Return);

/// <summary>An account's performance, as the ledger measures it from its daily returns.</summary>
public sealed record PerformanceView(
    DateOnly? From,
    DateOnly? Through,
    int Returns,
    decimal? TotalReturn,
    decimal? AnnualizedReturn,
    decimal? Volatility,
    decimal? SharpeRatio,
    decimal? MaximumDrawdown,
    bool IsRanked);

/// <summary>One account: where it is held, what it holds, what it's worth, how it has done.</summary>
/// <param name="Type">The ledger's kind of account: Brokerage, RetirementPlan, Deposit, CreditCard or Loan.</param>
/// <param name="Institution">Where it is held.</param>
/// <param name="Number">Its number there, shortened to its last four characters.</param>
/// <param name="Description">An optional note shown under its name.</param>
/// <param name="IsPlayMoney">Whether it is a Play Money account (at the simulated broker): the person may enter its holdings by
/// hand.</param>
/// <param name="Currency">The currency its figures are shown in: at first <paramref name="HomeCurrency"/>.</param>
/// <param name="HomeCurrency">The base currency of the portfolio it sits in, which it opens in.  An account has no currency
/// of its own (model-rules.md): it holds securities and cash, each in its own currency.</param>
/// <param name="IsTradable">Whether a model can trade it: a brokerage account that isn't read-only.</param>
/// <param name="IsFavorite">Whether the signed-in person has starred it.</param>
/// <param name="Views">The same account's figures in each other currency the tenant has.</param>
public sealed record AccountView(
    Guid AccountId,
    string Name,
    string Type,
    string Institution,
    string? Number,
    decimal? MarketValue,
    decimal Cash,
    decimal NetContributions,
    decimal? Gain,
    string? ModelName,
    IReadOnlyList<HoldingView> Holdings,
    PerformanceView? Performance,
    IReadOnlyList<DayView> Days,
    string? Description = null,
    bool IsPlayMoney = false,
    string Currency = Currencies.Dollar,
    string HomeCurrency = Currencies.Dollar,
    IReadOnlyDictionary<string, AccountView>? Views = null,
    bool IsTradable = false,
    bool IsFavorite = false)
{
    /// <summary>The currencies it can be shown in, its own first.</summary>
    public IReadOnlyList<string> Choices => Views is null ? [Currency] : [HomeCurrency, .. Views.Keys.Where(key => key != HomeCurrency).Order(StringComparer.Ordinal)];

    /// <summary>Its figures in a currency, or as they are when that currency isn't one the tenant has.</summary>
    public AccountView In(string? currency) => currency is null || currency == Currency ? this : Views?.GetValueOrDefault(currency) ?? this;
}

/// <summary>
/// A portfolio: what it's worth now (its accounts' values, live), what it holds across them, its books (measured by the
/// ledger at each close), and what it contains, in the household's order.
/// </summary>
/// <param name="Holdings">Its accounts' holdings added up, asset by asset: the largest first, cash last.</param>
/// <param name="Performance">Its statistics; null until the ledger has measured it.</param>
/// <param name="NetFlows">What has come in less what has gone out, over its books.</param>
/// <param name="Portfolios">The portfolios in it.</param>
/// <param name="Accounts">The accounts in it directly (not in its portfolios).</param>
/// <param name="IsFavorite">Whether the signed-in person has starred it.</param>
/// <param name="Days">Its books at each close.</param>
/// <param name="ModelName">The model that governs it: its own, or the nearest parent's; null when none does (tracked, not
/// managed).</param>
/// <param name="IsModelInherited">Whether that model is a parent's.</param>
/// <param name="Restricted">Its restricted list: its own and every parent's, by symbol.</param>
/// <param name="Description">An optional note shown under its name.</param>
/// <param name="Currency">The currency its figures are in: at first its base currency.  Every value is converted at the
/// latest published rate; a holding in a currency with a rate of zero (Play Money in dollars) counts zero.</param>
/// <param name="BaseCurrency">Its base currency, which the person chooses on its page.</param>
/// <param name="Views">The same portfolio's figures in each other currency the tenant has.</param>
/// <param name="PrimaryAccountId">Its primary brokerage account, if the person chose one.</param>
/// <param name="Model">The model that governs it, in full; null when none does.</param>
/// <param name="PrimaryChoices">The tradable accounts beneath it when more than one of them holds the same currency, so a
/// primary is needed (model-rules.md rule 4); empty when each currency is held by one, and the choice isn't shown.</param>
/// <param name="Restrictions">Its restricted list in full: each restriction, and the portfolio that set it.</param>
/// <param name="Charts">The charts in it.</param>
public sealed record PortfolioView(
    Guid PortfolioId,
    string Name,
    decimal? MarketValue,
    IReadOnlyList<HoldingView> Holdings,
    PerformanceView? Performance,
    decimal NetFlows,
    IReadOnlyList<PortfolioView> Portfolios,
    IReadOnlyList<AccountView> Accounts,
    bool IsFavorite,
    IReadOnlyList<DayView> Days,
    string? ModelName,
    bool IsModelInherited,
    IReadOnlyList<string> Restricted,
    string? Description = null,
    string Currency = Currencies.Dollar,
    string BaseCurrency = Currencies.Dollar,
    IReadOnlyDictionary<string, PortfolioView>? Views = null,
    Guid? PrimaryAccountId = null,
    IReadOnlyList<AccountView>? PrimaryChoices = null,
    ModelView? Model = null,
    IReadOnlyList<RestrictionView>? Restrictions = null,
    IReadOnlyList<ChartView>? Charts = null)
{
    /// <summary>The currencies it can be shown in, alphabetically.</summary>
    public IReadOnlyList<string> Choices => Views is null ? [Currency] : [.. Views.Keys.Append(Currency).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>
    /// The portfolio's figures in a currency: worth, holdings, statistics, paid in and days all converted.  Its structure
    /// (portfolios, accounts, model) is the same in every currency.
    /// </summary>
    public PortfolioView In(string? currency) => currency is null || currency == Currency ? this : Views?.GetValueOrDefault(currency) ?? this;
}

/// <summary>What the person sees of their tenants: a person may belong to several (their household, an adviser's firm).</summary>
/// <param name="TenantIds">Their tenants, as the ledger lists them.</param>
/// <param name="AsOf">The time of the latest price their values use; null while they have none.</param>
/// <param name="Accounts">Every tenant's accounts, tenant by tenant.</param>
/// <param name="Portfolios">Every tenant's first-level portfolios (the household itself is never shown), in the household's
/// order, tenant by tenant.</param>
/// <param name="Unfiled">Active accounts in no portfolio, so they don't disappear.</param>
/// <param name="Favorites">The members the signed-in person has starred, in their order: the dashboard's cards.</param>
/// <param name="Charts">The charts at the top level.</param>
/// <param name="Alerts">The household's errors and warnings, errors first.</param>
public sealed record LedgerView(
    IReadOnlyList<Guid> TenantIds,
    DateTimeOffset? AsOf,
    IReadOnlyList<AccountView> Accounts,
    IReadOnlyList<PortfolioView> Portfolios,
    IReadOnlyList<AccountView> Unfiled,
    IReadOnlyList<StarredView> Favorites,
    IReadOnlyList<ChartView>? Charts = null,
    IReadOnlyList<AlertView>? Alerts = null)
{
    /// <summary>The household's errors, warnings and information, in that order.</summary>
    public IReadOnlyList<AlertView> AllAlerts => Alerts ?? [];

    /// <summary>The charts at the top level.</summary>
    public IReadOnlyList<ChartView> TopCharts => Charts ?? [];
}

/// <summary>
/// A chart (founder, November 28): a node of its own in the household's tree, added and deleted like a portfolio, holding
/// no money.  What it shows is only what the person put in it: its members, portfolios or accounts anywhere in the household.
/// </summary>
/// <param name="MemberIds">Its members, in their order: portfolios at its own level.</param>
/// <param name="IsFavorite">Whether the signed-in person has starred it.</param>
/// <param name="Period">The window it shows, remembered on the chart.</param>
public sealed record ChartView(Guid ChartId, string Name, IReadOnlyList<Guid> MemberIds, bool IsFavorite, string? Description = null, ChartPeriod Period = ChartPeriod.OneYear);

/// <summary>An error, a warning or information the ledger's rules raised (founder, November 28: a card of its own on the
/// dashboard, the whole list on the compliance page).</summary>
/// <param name="Message">What is wrong, in one plain sentence: all the dashboard shows.</param>
/// <param name="Subject">What it's about: an account, a portfolio, a security.</param>
/// <param name="Href">Its page, if it has one.</param>
/// <param name="Detail">The particulars, for the compliance page.</param>
public sealed record AlertView(Guid AlertId, AlertSeverity Severity, string Message, string Subject, string? Href, string? Detail = null)
{
    /// <summary>Its place in a list: errors, then warnings, then information.</summary>
    public int Rank => Severity switch { AlertSeverity.Error => 0, AlertSeverity.Warning => 1, _ => 2 };
}

/// <summary>
/// A model's thermostat in one currency (the ledger's ModelThermostat): how much its stocks have been moving, and so the
/// share invested under its risk setting; or why it can't be measured yet.
/// </summary>
/// <param name="Volatility">Its stocks' recent volatility, annualized.</param>
/// <param name="InvestedShare">The share invested (the rest is cash); null while it can't be measured.</param>
public sealed record ThermostatView(string Currency, decimal? InvestedShare, decimal? Volatility, DateOnly? Through, string? Reason);

/// <summary>A star put on or taken off a member.</summary>
public sealed record StarChange(Guid NodeId, bool Starred);

/// <summary>A member the person has starred: a card on their dashboard.  Exactly one of the three is set.</summary>
public sealed record StarredView(Guid NodeId, string Name, PortfolioView? Portfolio = null, AccountView? Account = null, ChartView? Chart = null);

/// <summary>The ledger couldn't be read (down, or answering with an error); the page says so.</summary>
public sealed class LedgerUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The ledger didn't take a change (or the website wouldn't send it); the message is for the person.</summary>
public sealed class LedgerWriteException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A restriction on a portfolio: a security it won't hold (founder, November 27), by ticker or currency code, in any currency.
/// One a parent set is a hard no here: only the portfolio that set it can lift it.
/// </summary>
/// <param name="Scheme">What the code is: a ticker, or a currency's code.</param>
/// <param name="Code">The ticker or code.</param>
/// <param name="SetById">The portfolio that set it.</param>
/// <param name="SetBy">That portfolio's name (the household's: "Household").</param>
/// <param name="IsInherited">Whether a parent set it.</param>
public sealed record RestrictionView(string Scheme, string Code, Guid SetById, string SetBy, bool IsInherited);

/// <summary>A step of the breadcrumb trail: a page above this one, and its address.</summary>
public sealed record Crumb(string Label, string Href);
