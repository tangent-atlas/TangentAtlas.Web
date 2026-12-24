// <copyright file="ConciergeAllowance.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Concierge;

/// <summary>
/// Counts the messages sent to the concierge each day, a person's and everyone's, so what it costs has a ceiling.  In
/// memory: a restart starts the day again, and the hard limit is the one set in Anthropic's console.
/// </summary>
/// <param name="options">The limits.</param>
/// <param name="time">The clock.</param>
public sealed class ConciergeAllowance(ConciergeOptions options, TimeProvider time)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, int> sent = new(StringComparer.Ordinal);
    private DateOnly day;
    private int total;

    /// <summary>Takes one message from a person's allowance; false when there is none left today (UTC).</summary>
    public bool TryTake(string personId)
    {
        lock (this.gate)
        {
            var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            if (today != this.day)
            {
                (this.day, this.total) = (today, 0);
                this.sent.Clear();
            }

            var mine = this.sent.GetValueOrDefault(personId);
            if (mine >= options.PersonDailyLimit || this.total >= options.SiteDailyLimit)
            {
                return false;
            }

            this.sent[personId] = mine + 1;
            this.total++;
            return true;
        }
    }
}
