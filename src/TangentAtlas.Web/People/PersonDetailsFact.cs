// <copyright file="PersonDetailsFact.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.People;

/// <summary>A question and its answer, in words.</summary>
/// <param name="Label">The question.</param>
/// <param name="Answer">The answer; null if there is none.</param>
/// <param name="IsNeeded">Whether a broker is likely to insist on one.</param>
public sealed record PersonDetailsFact(string Label, string? Answer, bool IsNeeded = true)
{
    /// <summary>Only the question, so what it says never reaches a log.</summary>
    /// <returns>The question.</returns>
    public override string ToString() => this.Label;
}
