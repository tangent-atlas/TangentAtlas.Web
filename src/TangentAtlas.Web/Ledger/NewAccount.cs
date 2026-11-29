using System.Globalization;
using AtlasLedger.Model;

namespace TangentAtlas.Web.Ledger;

/// <summary>
/// The kinds of Play Money account a person can add: a brokerage account (it trades, under its portfolio's model), and
/// read-only checking, savings, credit card and loan accounts whose balances are entered by hand.
/// </summary>
public enum NewAccountKind
{
    /// <summary>A brokerage account: it trades.</summary>
    Brokerage,

    /// <summary>A checking account: read-only, its balance entered by hand.</summary>
    Checking,

    /// <summary>A savings account: read-only, its balance entered by hand.</summary>
    Savings,

    /// <summary>A credit card: read-only, what is owed entered by hand.</summary>
    CreditCard,

    /// <summary>A loan: read-only, what is owed entered by hand.</summary>
    Loan,
}

/// <summary>A new Play Money account, as the person sets it up.</summary>
/// <param name="PortfolioId">The portfolio it goes in, or the household for the top level.</param>
/// <param name="Kind">What kind of account.</param>
/// <param name="Name">Its name (up to 32 characters).</param>
/// <param name="Description">An optional note shown under its name.</param>
/// <param name="Amount">For a brokerage account, checking or savings, the Play Money in it; for a card or a loan, what is
/// owed.  In Play Money (PMD), zero or more.</param>
public sealed record NewAccountPlan(
    Guid TenantId,
    Guid PortfolioId,
    NewAccountKind Kind,
    string Name,
    string? Description,
    decimal Amount);

/// <summary>What the website writes for a new account: its rows in one batch, then its opening balance (if any).</summary>
public sealed record NewAccountWrite(Guid AccountId, LedgerScript Rows, TransactionMessage? Balance);

/// <summary>
/// Builds the ledger writes for a new Play Money account in a portfolio: its node, account (at the Play Money broker, added
/// if the household has none), its number, its place last in the portfolio, and its starting balance as an event.  Every
/// kind but brokerage is read-only: it counts in its portfolio but is never traded.
/// </summary>
public static class NewAccounts
{
    /// <summary>The most Play Money (or debt) an account starts with.</summary>
    public const decimal MaximumAmount = NewPortfolios.MaximumStartingCash;

    /// <summary>What the page calls a kind.</summary>
    public static string Label(NewAccountKind kind) => kind switch
    {
        NewAccountKind.Brokerage => "Brokerage",
        NewAccountKind.Checking => "Checking",
        NewAccountKind.Savings => "Savings",
        NewAccountKind.CreditCard => "Credit card",
        NewAccountKind.Loan => "Loan",
        _ => kind.ToString(),
    };

    /// <summary>Whether a kind holds what is owed (a card, a loan) rather than money.</summary>
    public static bool IsOwed(NewAccountKind kind) => kind is NewAccountKind.CreditCard or NewAccountKind.Loan;

    /// <summary>What the page calls the amount for a kind.</summary>
    public static string AmountLabel(NewAccountKind kind) => kind switch
    {
        NewAccountKind.Brokerage => "Play Money to start with",
        NewAccountKind.CreditCard or NewAccountKind.Loan => "What is owed",
        _ => "Balance",
    };

    /// <summary>The ledger's kind of account.</summary>
    public static AccountType TypeOf(NewAccountKind kind) => kind switch
    {
        NewAccountKind.Brokerage => AccountType.Brokerage,
        NewAccountKind.Checking or NewAccountKind.Savings => AccountType.Deposit,
        NewAccountKind.CreditCard => AccountType.CreditCard,
        _ => AccountType.Loan,
    };

    /// <summary>What is wrong with a plan, in the person's words; empty when it can be written.</summary>
    public static IReadOnlyList<string> Problems(NewAccountPlan plan, NewPortfolioContext context)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        var problems = new List<string>();
        NewPortfolios.NameProblems(plan.Name, plan.Description, problems);
        if (!Enum.IsDefined(plan.Kind))
        {
            problems.Add("Choose what kind of account.");
        }

        if (plan.Amount < 0m || plan.Amount > MaximumAmount)
        {
            problems.Add($"{AmountLabel(plan.Kind)}: from 0 to {Currencies.Format(MaximumAmount, Currencies.PlayMoney)}.");
        }
        else if (decimal.Round(plan.Amount, 2) != plan.Amount)
        {
            problems.Add($"{AmountLabel(plan.Kind)}: to the cent, two places at most.");
        }

        // In a portfolio, or at the top level, in no portfolio (founder, November 27): tracked there, governed by no model.
        if (plan.PortfolioId != context.HouseholdId && !context.Places.Any(place => place.NodeId == plan.PortfolioId))
        {
            problems.Add("Choose the portfolio it goes in.");
        }

        return problems;
    }

    /// <summary>The writes for a plan with no problems.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="context">The tenant, as the person's Replica has it.</param>
    /// <param name="now">The time (its balance's, and the trading day it is in the portfolio from).</param>
    /// <param name="newKey">Makes a new key.</param>
    public static NewAccountWrite Build(NewAccountPlan plan, NewPortfolioContext context, DateTimeOffset now, Func<Guid> newKey)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(newKey);
        if (Problems(plan, context) is { Count: > 0 } problems)
        {
            throw new ArgumentException(string.Join(" ", problems), nameof(plan));
        }

        var rows = new List<LedgerScriptOperation>();
        var name = plan.Name.Trim();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, LedgerPageTime.NewYork).DateTime);
        var accountId = newKey();
        var brokerId = context.PlayMoneyBrokerId ?? newKey();
        if (context.PlayMoneyBrokerId is null)
        {
            rows.Add(NewPortfolios.InsertRow("Institution", new InstitutionDto { InstitutionId = brokerId, Name = NewPortfolios.PlayMoneyBroker, Source = EventSource.Simulator }));
        }

        var number = NewPortfolios.NextAccountNumber(context.AccountNumbers);
        rows.Add(NewPortfolios.InsertRow("Node", new NodeDto
        {
            NodeId = accountId,
            DisplayName = name,
            FullName = NewPortfolios.Clip($"{name}: Play Money {Label(plan.Kind).ToLowerInvariant()}", 64),
            Description = NewPortfolios.DescriptionOf(plan.Description),
            NodeStatus = NodeStatus.Active,
            NodeType = NodeType.Account,
        }));
        rows.Add(NewPortfolios.InsertRow("Account", new AccountDto
        {
            AccountId = accountId,
            AccountType = TypeOf(plan.Kind),
            InstitutionId = brokerId,
            ExternalAccountId = number,
            IsReadOnly = plan.Kind != NewAccountKind.Brokerage,
        }));
        if (plan.Kind == NewAccountKind.Brokerage)
        {
            rows.Add(NewPortfolios.InsertRow("Brokerage", new BrokerageDto { AccountId = accountId, BrokerageType = BrokerageType.Taxable }));
        }

        rows.Add(NewPortfolios.InsertRow("Symbol", new SymbolDto { Scheme = SymbolScheme.Custodian, Code = number, NodeId = accountId }));
        rows.Add(NewPortfolios.InsertRow("Edge", new EdgeDto { ChildNodeId = accountId, ParentNodeId = plan.PortfolioId, Position = context.NextPosition.GetValueOrDefault(plan.PortfolioId), Since = today }));

        // The starting balance, as the test household's are: a deposit for a brokerage account, a balance entered by hand
        // otherwise (owed amounts negative).
        TransactionMessage? balance = null;
        if (plan.Amount > 0m)
        {
            var amount = IsOwed(plan.Kind) ? -plan.Amount : plan.Amount;
            var movement = new CashMovementEvent
            {
                AccountId = accountId,
                TradeDate = today,
                Method = plan.Kind == NewAccountKind.Brokerage ? CashMethod.Ach : CashMethod.Other,
                Items = [new ActivityItem(NewPortfolios.PlayMoneyCash(rows, context, newKey), amount, amount)],
            };
            balance = new TransactionMessage
            {
                TransactionId = newKey(),
                Events = [EventMessages.From(movement, newKey(), EventSource.Simulator, $"play-money-opening-{accountId:N}", now, now)],
            };
        }

        return new NewAccountWrite(accountId, new LedgerScript(rows), balance);
    }
}
