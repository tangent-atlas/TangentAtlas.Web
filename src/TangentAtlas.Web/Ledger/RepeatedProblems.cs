// <copyright file="RepeatedProblems.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// Keeps a repeating problem to one line in the log (founder, November 29: the log holds what needs to be known; what can
/// be looked up lives elsewhere).  The first time a problem is seen it is logged; while it goes on, it is logged again at
/// most once an <see cref="Interval"/>, as a reminder that it hasn't gone away; when it clears, the caller can say so once.
/// A problem is named by a key: what failed, such as "ledger" (it can't be reached).  The ledger has the same class.
/// </summary>
public sealed class RepeatedProblems(TimeProvider? time = null)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> logged = new(StringComparer.Ordinal);
    private readonly TimeProvider time = time ?? TimeProvider.System;

    /// <summary>Gets or initializes how long a problem that goes on is kept out of the log before it is logged again.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Notes that a problem happened, and says whether to log it: the first time, and then once an interval while it goes on.</summary>
    public bool ShouldLog(string key)
    {
        var now = this.time.GetUtcNow();
        var log = false;
        this.logged.AddOrUpdate(
            key,
            _ =>
            {
                log = true;
                return now;
            },
            (_, last) =>
            {
                log = now - last >= this.Interval;
                return log ? now : last;
            });
        return log;
    }

    /// <summary>Notes that a problem has cleared, and says whether it was one that had been logged (so its end can be said once).</summary>
    public bool Cleared(string key) => !this.logged.IsEmpty && this.logged.TryRemove(key, out _);
}
