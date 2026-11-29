using System.Globalization;
using AtlasLedger.Model;

namespace TangentAtlas.Web.Ledger;

/// <summary>A new chart, as the person describes it.  It goes where "+ New" was chosen and starts unstarred (founder,
/// November 28: "Items are always added at the level in the hierarchy where the option appears. Items are always
/// unstarred until the user stars them.").</summary>
/// <param name="ParentId">Where "+ New" was chosen: the household (the top level) or a portfolio.</param>
/// <param name="MemberIds">What it compares, in order: portfolios at that same level.</param>
public sealed record NewChartPlan(Guid TenantId, string Name, string? Description, Guid ParentId, IReadOnlyList<Guid> MemberIds);

/// <summary>One member's line on a chart: the growth of $1,000,000 at each close, and its figures over the period.</summary>
/// <param name="Points">The value at each close, from the chart's start; none for a member with no measured close yet.</param>
/// <param name="Figures">Its figures over the same days.</param>
public sealed record ChartLine(Guid NodeId, string Name, IReadOnlyList<(DateOnly Date, decimal Value)> Points, PerformanceFigures? Figures);

/// <summary>A chart, drawn: each member's line from the same start, the later of its members' first closes.</summary>
/// <param name="From">The start: the close every line starts at $1,000,000 from; with nothing measured, the period's start.</param>
/// <param name="Through">The last close any member has; with nothing measured, today.</param>
public sealed record ChartPicture(DateOnly? From, DateOnly Through, IReadOnlyList<ChartLine> Lines)
{
    /// <summary>Whether any line has something to draw.</summary>
    public bool HasData => Lines.Any(line => line.Points.Count > 1);
}

/// <summary>
/// Charts (founder, November 28): a node of its own in the household's tree, added and deleted like a portfolio; what it
/// compares is only what the person put in it: portfolios at its own level (portfolios are how comparable things are
/// grouped; accounts aren't compared).  Each line is the growth of $1,000,000 by the portfolio's time-weighted return (the
/// ledger's daily returns, so money paid in or taken out moves nothing), from the later start of the members, so every line
/// starts together.  The figures underneath are measured over the same days by the ledger's own function.  Its window is
/// remembered on the chart (its Chart row).  These are the household's own records, not a simulation: nothing here says
/// what would happen.
/// </summary>
public static class Charts
{
    /// <summary>What each line starts at.</summary>
    public const decimal Start = 1_000_000m;

    /// <summary>The window a chart opens with until someone chooses another: a full year, whatever the date.</summary>
    public const ChartPeriod DefaultPeriod = ChartPeriod.OneYear;

    /// <summary>The most members a chart compares (each one a line; more can't be told apart).</summary>
    public const int MostMembers = 8;

    /// <summary>The periods, with their labels, in the order investment sites show them.</summary>
    public static IReadOnlyList<(ChartPeriod Period, string Label)> Periods { get; } =
    [
        (ChartPeriod.OneMonth, "1M"),
        (ChartPeriod.ThreeMonths, "3M"),
        (ChartPeriod.YearToDate, "YTD"),
        (ChartPeriod.OneYear, "1Y"),
        (ChartPeriod.ThreeYears, "3Y"),
        (ChartPeriod.FiveYears, "5Y"),
        (ChartPeriod.All, "All"),
    ];

    /// <summary>A window in words, for the dashboard's card.</summary>
    public static string Describe(ChartPeriod period) => period switch
    {
        ChartPeriod.OneMonth => "1 month",
        ChartPeriod.ThreeMonths => "3 months",
        ChartPeriod.YearToDate => "Year to date",
        ChartPeriod.OneYear => "1 year",
        ChartPeriod.ThreeYears => "3 years",
        ChartPeriod.FiveYears => "5 years",
        _ => "All",
    };

    /// <summary>What is wrong with a new chart, in the person's words; empty when it can be written.</summary>
    public static IReadOnlyList<string> Problems(NewChartPlan plan, NewPortfolioContext context)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        var problems = new List<string>();
        NewPortfolios.NameProblems(plan.Name, plan.Description, problems);
        if (!context.Places.Any(place => place.NodeId == plan.ParentId))
        {
            problems.Add("Choose where it goes.");
        }

        if (plan.MemberIds.Distinct().Count() > MostMembers)
        {
            problems.Add($"A chart compares at most {MostMembers}.");
        }

        return problems;
    }

    /// <summary>The rows for a new chart: its node, its place, its window and its members.  No star: the person stars it.</summary>
    public static (Guid ChartId, IReadOnlyList<LedgerScriptOperation> Rows) Build(NewChartPlan plan, NewPortfolioContext context, DateTimeOffset now, Func<Guid> newKey)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(newKey);
        if (Problems(plan, context) is { Count: > 0 } problems)
        {
            throw new ArgumentException(string.Join(" ", problems), nameof(plan));
        }

        var chartId = newKey();
        var name = plan.Name.Trim();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, LedgerPageTime.NewYork).DateTime);
        var rows = new List<LedgerScriptOperation>
        {
            NewPortfolios.InsertRow("Node", new NodeDto { NodeId = chartId, DisplayName = name, FullName = name, Description = NewPortfolios.DescriptionOf(plan.Description), NodeStatus = NodeStatus.Active, NodeType = NodeType.Chart }),
            NewPortfolios.InsertRow("Edge", new EdgeDto { ChildNodeId = chartId, ParentNodeId = plan.ParentId, Position = context.NextPosition.GetValueOrDefault(plan.ParentId), Since = today }),
            NewPortfolios.InsertRow("Chart", new ChartDto { ChartId = chartId, Period = DefaultPeriod }),
        };
        rows.AddRange(plan.MemberIds.Distinct().Select((nodeId, position) => NewPortfolios.InsertRow("ChartMember", new ChartMemberDto { ChartId = chartId, NodeId = nodeId, Position = position })));
        return (chartId, rows);
    }

    /// <summary>The row that remembers a chart's window: a new one, or the chart's own changed.</summary>
    /// <param name="existing">The chart's row now, if it has one, and its version.</param>
    public static LedgerScriptOperation PeriodChange(Guid chartId, ChartPeriod period, long? existing) =>
        existing is { } rowVersion
            ? NewPortfolios.UpdateRow("Chart", new { ChartId = chartId }, new ChartDto { ChartId = chartId, Period = period, RowVersion = rowVersion })
            : NewPortfolios.InsertRow("Chart", new ChartDto { ChartId = chartId, Period = period });

    /// <summary>
    /// The rows that make a chart's members the ones given, in their order: each new one added, each one left out
    /// deleted, each one kept moved to its place.
    /// </summary>
    /// <param name="chartId">The chart.</param>
    /// <param name="existing">Its members now: each node, its position and its row's version.</param>
    /// <param name="wanted">What it should show, in order.</param>
    public static IReadOnlyList<LedgerScriptOperation> MembersChange(Guid chartId, IReadOnlyList<(Guid NodeId, int Position, long RowVersion)> existing, IReadOnlyList<Guid> wanted)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(wanted);
        var rows = new List<LedgerScriptOperation>();
        var now = existing.ToDictionary(member => member.NodeId);
        var order = wanted.Distinct().ToArray();
        foreach (var gone in existing.Where(member => !order.Contains(member.NodeId)))
        {
            rows.Add(NewPortfolios.DeleteRow("ChartMember", new { ChartId = chartId, gone.NodeId }, gone.RowVersion));
        }

        for (var position = 0; position < order.Length; position++)
        {
            var nodeId = order[position];
            if (!now.TryGetValue(nodeId, out var member))
            {
                rows.Add(NewPortfolios.InsertRow("ChartMember", new ChartMemberDto { ChartId = chartId, NodeId = nodeId, Position = position }));
            }
            else if (member.Position != position)
            {
                rows.Add(NewPortfolios.UpdateRow("ChartMember", new { ChartId = chartId, NodeId = nodeId }, new ChartMemberDto { ChartId = chartId, NodeId = nodeId, Position = position, RowVersion = member.RowVersion }));
            }
        }

        return rows;
    }

    /// <summary>
    /// What a chart can compare: the portfolios at its own level (founder, November 28: "This list should pick out only the
    /// portfolios that are available at the current level of the hierarchy").  At the top level, the household's portfolios;
    /// in a portfolio, the portfolios in it.
    /// </summary>
    /// <param name="view">The person's view.</param>
    /// <param name="parentId">Where the chart is: a portfolio, or anything else (the household) for the top level.</param>
    public static IReadOnlyList<PortfolioView> ChoicesOf(LedgerView? view, Guid parentId) =>
        LedgerProjection.FindPortfolio(view, parentId) is { } portfolio ? portfolio.Portfolios : view?.Portfolios ?? [];

    /// <summary>The portfolio a chart is in, or Guid.Empty for one at the top level.</summary>
    public static Guid ParentOf(LedgerView? view, Guid chartId) =>
        view?.Portfolios.SelectMany(LedgerProjection.Flatten).FirstOrDefault(portfolio => (portfolio.Charts ?? []).Any(chart => chart.ChartId == chartId))?.PortfolioId ?? Guid.Empty;

    /// <summary>A chart's members, found in the view: each portfolio, its name and its closes.</summary>
    public static IReadOnlyList<(Guid NodeId, string Name, IReadOnlyList<DayView> Days)> MembersOf(ChartView chart, LedgerView? view)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return [.. chart.MemberIds.Select(nodeId => LedgerProjection.FindPortfolio(view, nodeId)).OfType<PortfolioView>().Select(portfolio => (portfolio.PortfolioId, portfolio.Name, portfolio.Days))];
    }

    /// <summary>When a period starts, counted back from the last close.</summary>
    public static DateOnly? StartOf(ChartPeriod period, DateOnly through) => period switch
    {
        ChartPeriod.OneMonth => through.AddMonths(-1),
        ChartPeriod.ThreeMonths => through.AddMonths(-3),
        ChartPeriod.YearToDate => new DateOnly(through.Year, 1, 1).AddDays(-1),
        ChartPeriod.OneYear => through.AddYears(-1),
        ChartPeriod.ThreeYears => through.AddYears(-3),
        ChartPeriod.FiveYears => through.AddYears(-5),
        _ => null,
    };

    /// <summary>
    /// Draws a chart: each member's daily returns from the common start (the later of the period's start and every member's
    /// first close) to the last close any has, as the growth of $1,000,000; and its figures over those days.  With nothing
    /// measured yet, an empty chart over the period ending today (founder: "just show an empty chart with the selected time
    /// frame").
    /// </summary>
    /// <param name="members">The members (<see cref="MembersOf"/>).</param>
    /// <param name="period">The window.</param>
    /// <param name="today">Today, in New York: where an empty chart ends.</param>
    /// <param name="riskFree">Each day's risk-free return, for the Sharpe ratio; a day missing counts none.</param>
    public static ChartPicture Draw(IReadOnlyList<(Guid NodeId, string Name, IReadOnlyList<DayView> Days)> members, ChartPeriod period, DateOnly today, IReadOnlyDictionary<DateOnly, double>? riskFree = null)
    {
        ArgumentNullException.ThrowIfNull(members);
        riskFree ??= new Dictionary<DateOnly, double>();

        // Each member's returns by close; a member with none yet has an empty line.
        var measured = members.Select(member => (member, Returns: member.Days.Where(day => day.Return is not null).ToDictionary(day => day.Date, day => (double)day.Return!.Value))).ToArray();
        var drawn = measured.Where(item => item.Returns.Count > 0).ToArray();
        if (drawn.Length == 0)
        {
            return new ChartPicture(StartOf(period, today), today, [.. members.Select(member => new ChartLine(member.NodeId, member.Name, [], null))]);
        }

        // The start is the close before each member's first return: every line is $1,000,000 there.
        var through = drawn.Max(item => item.Returns.Keys.Max());
        var from = drawn.Max(item => FirstClose(item.member.Days, item.Returns.Keys.Min()));
        if (StartOf(period, through) is { } periodStart && periodStart > from)
        {
            from = periodStart;
        }

        var dates = drawn.SelectMany(item => item.Returns.Keys).Where(date => date > from && date <= through).Distinct().Order().ToArray();
        var lines = new List<ChartLine>();
        foreach (var (member, returns) in measured)
        {
            if (returns.Count == 0)
            {
                lines.Add(new ChartLine(member.NodeId, member.Name, [], null));
                continue;
            }

            var level = Start;
            var points = new List<(DateOnly, decimal)> { (from, Start) };
            var daily = new List<double>();
            var rates = new List<double>();
            foreach (var date in dates)
            {
                // A day it has no return for (not yet open, or a holiday where it is) leaves it where it was.
                if (returns.TryGetValue(date, out var day))
                {
                    level *= 1m + (decimal)day;
                    daily.Add(day);
                    rates.Add(riskFree.GetValueOrDefault(date));
                }

                points.Add((date, Math.Round(level, 2)));
            }

            lines.Add(new ChartLine(member.NodeId, member.Name, points, daily.Count > 0 ? Performance.Measure(daily, rates) : null));
        }

        return new ChartPicture(from, through, lines);
    }

    /// <summary>The close before a member's first return: its first close, where its value starts.</summary>
    private static DateOnly FirstClose(IReadOnlyList<DayView> days, DateOnly firstReturn) =>
        days.Where(day => day.Date < firstReturn).Select(day => day.Date).DefaultIfEmpty(firstReturn.AddDays(-1)).Max();

    /// <summary>A line's figures for the table, as the portfolio cards write them.</summary>
    public static IReadOnlyList<CardFigure> FiguresOf(ChartLine line, bool hasRiskFree)
    {
        ArgumentNullException.ThrowIfNull(line);
        var english = CultureInfo.GetCultureInfo("en-US");
        var figures = line.Figures;
        string Percent(decimal? value) => value is { } number ? number.ToString("P1", english) : "—";
        return
        [
            new CardFigure("Return", Percent(figures?.TotalReturn)),
            new CardFigure("Annual return", figures is { Returns: >= 252 } ? Percent(figures.AnnualizedReturn) : "—"),
            new CardFigure("Volatility", Percent(figures?.Volatility)),
            new CardFigure("Sharpe ratio", hasRiskFree && figures?.SharpeRatio is { } sharpe ? sharpe.ToString("0.00", english) : "—"),
            new CardFigure("Worst drop", figures?.MaximumDrawdown is { } drop ? (drop == 0m ? "0%" : "−" + drop.ToString("P1", english)) : "—"),
            new CardFigure("$1M grew to", line.Points.Count > 1 ? Currencies.Short(line.Points[^1].Value, Currencies.Dollar) : "—"),
        ];
    }
}

/// <summary>The risk-free rate the chart's Sharpe ratios are measured against.</summary>
public static class ChartRates
{
    /// <summary>
    /// Each day's risk-free return, from the ledger's market history (the same cache the five-year preview uses); empty
    /// when it can't be had, and the Sharpe ratios are dashes.
    /// </summary>
    public static async Task<IReadOnlyDictionary<DateOnly, double>> RiskFreeAsync(MarketReturns returns, LiveLedgerLease lease, LedgerView? view, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(returns);
        ArgumentNullException.ThrowIfNull(lease);
        if (view?.TenantIds.FirstOrDefault() is not { } tenantId || tenantId == Guid.Empty)
        {
            return new Dictionary<DateOnly, double>();
        }

        try
        {
            var data = await returns.GetAsync((tickers, token) => lease.GetMarketHistoryAsync(tenantId, tickers, token), ["SPY"], cancellationToken);
            return data.RiskFree.GroupBy(pair => (int)pair[0]).ToDictionary(group => DateOnly.FromDayNumber(group.Key), group => group.Last()[1]);
        }
        catch (Exception exception) when (exception is LedgerUnavailableException or HttpRequestException or TaskCanceledException)
        {
            return new Dictionary<DateOnly, double>();
        }
    }
}
