// <copyright file="PersonDetailsStep.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.People;

/// <summary>A step in collecting a person's own details.</summary>
/// <param name="Slug">Its place in the address.</param>
/// <param name="Label">Its name.</param>
/// <param name="Facts">What it asks, with the answers so far.</param>
public sealed record PersonDetailsStep(string Slug, string Label, Func<PersonDetailsAnswer, IEnumerable<PersonDetailsFact>> Facts)
{
    /// <summary>What a broker is likely to need and hasn't been answered.</summary>
    /// <param name="details">The details as kept.</param>
    /// <returns>The names of the questions.</returns>
    public IReadOnlyList<string> Missing(PersonDetailsAnswer details) => [.. this.Facts(details).Where(fact => fact is { IsNeeded: true, Answer: null }).Select(fact => fact.Label)];

    /// <summary>Whether a broker is likely to accept the step left empty.</summary>
    /// <param name="details">The details as kept.</param>
    /// <returns>True if nothing in it is needed.</returns>
    public bool IsOptional(PersonDetailsAnswer details) => !this.Facts(details).Any(fact => fact.IsNeeded);

    /// <summary>Whether the step is finished: nothing needed is missing, and something is there.</summary>
    /// <param name="details">The details as kept.</param>
    /// <returns>True if it is.</returns>
    public bool IsDone(PersonDetailsAnswer details) => this.Facts(details).Any(fact => fact.Answer is not null) && this.Missing(details).Count == 0;
}
