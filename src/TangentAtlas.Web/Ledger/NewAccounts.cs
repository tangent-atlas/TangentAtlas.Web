// <copyright file="NewAccounts.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>
/// Builds the ledger writes for a new Play Money account in a portfolio: its node, account (at the Play Money broker, added
/// if the household has none), its number, its place last in the portfolio, and its starting balance as an event.  Every
/// kind but brokerage is read-only: it counts in its portfolio but is never traded.
/// </summary>
public static class NewAccounts
{
    /// <summary>The most Play Money (or debt) an account starts with.</summary>
    public const decimal MaximumAmount = NewPortfolios.MaximumStartingCash;

    /// <summary>The key in the New account page's address for the Play Money broker.</summary>
    public const string PlayMoneyKey = "play-money";

    private static IReadOnlyList<NewAccountInstitution> Brokers { get; } =
    [
        new(PlayMoneyKey, NewPortfolios.PlayMoneyBroker, null, "$1,000,000 or whatever you choose, to try things with", true),
        new("schwab", "Charles Schwab", "SCHW", "Linking comes later", false),
        new("interactive-brokers", "Interactive Brokers", "IBKR", "Linking comes later", false),
        new("fidelity", "Fidelity", null, "Linking comes later", false),
    ];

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
        NewAccountKind.Brokerage => "Opening balance",
        NewAccountKind.CreditCard or NewAccountKind.Loan => "What is owed",
        _ => "Balance",
    };

    /// <summary>A kind in the New account page's address: "brokerage", "credit-card".</summary>
    public static string Slug(NewAccountKind kind) => Label(kind).ToLowerInvariant().Replace(' ', '-');

    /// <summary>The kind an address names, if any.</summary>
    public static NewAccountKind? FromSlug(string? slug) =>
        Enum.GetValues<NewAccountKind>().Cast<NewAccountKind?>().FirstOrDefault(kind => Slug(kind!.Value) == slug);

    /// <summary>
    /// Where an account of a kind can be (founder, December 2: the kind first, then the brokers as tiles with their logos):
    /// for a brokerage account the Play Money broker and the brokers to link later; for the others Play Money, its balance
    /// entered by hand, and the person's own bank or card, through Plaid later.
    /// </summary>
    public static IReadOnlyList<NewAccountInstitution> InstitutionsFor(NewAccountKind kind) => kind == NewAccountKind.Brokerage ? Brokers : Banks(kind);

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

    /// <summary>
    /// The brokerage account to name the portfolio's primary broker as a second one is added (founder, December 2): the one
    /// it already trades through, so adding an account never stops its model.  None when the new account isn't a brokerage
    /// account, the portfolio has no brokerage account yet (the new one is the primary by being the only one), or it already
    /// names one, or has several and names none (the person chooses).
    /// </summary>
    /// <param name="kind">The new account's kind.</param>
    /// <param name="portfolio">The portfolio it is going into, as the person's Replica has it.</param>
    /// <returns>The account to name, or none.</returns>
    public static Guid? PrimaryToKeep(NewAccountKind kind, PortfolioView? portfolio) =>
        kind == NewAccountKind.Brokerage && portfolio is { PrimaryChoices: { Count: 1 } brokers } && brokers[0].AccountId != portfolio.PrimaryAccountId
            ? brokers[0].AccountId
            : null;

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
            // The Play Money broker settles in Play Money (model 1.2): its cash first, so the broker's settlement asset exists.
            var settlement = NewPortfolios.PlayMoneyCash(rows, context, newKey);
            rows.Add(NewPortfolios.InsertRow("Institution", new InstitutionDto { InstitutionId = brokerId, Name = NewPortfolios.PlayMoneyBroker, Source = EventSource.Simulator, SettlementAssetId = settlement }));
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
                Items = [new ActivityItem(context.PlayMoneyId ?? CurrencyAssets.PlayMoneyId, amount, amount)],
            };
            balance = new TransactionMessage
            {
                TransactionId = newKey(),
                Events = [EventMessages.From(movement, newKey(), EventSource.Simulator, $"play-money-opening-{accountId:N}", now, now)],
            };
        }

        return new NewAccountWrite(accountId, new LedgerScript(rows), balance);
    }

    private static IReadOnlyList<NewAccountInstitution> Banks(NewAccountKind kind) =>
    [
        new(PlayMoneyKey, "Play Money", null, IsOwed(kind) ? "What is owed, entered by hand" : "Its balance, entered by hand", true),
        new("linked", IsOwed(kind) ? "Your card or lender" : "Your bank", null, "Linking comes later", false),
    ];
}
