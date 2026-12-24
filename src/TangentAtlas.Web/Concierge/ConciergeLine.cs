// <copyright file="ConciergeLine.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Concierge;

/// <summary>One line of the conversation, as the panel shows it.</summary>
/// <param name="IsPerson">Whether the person said it, not the concierge.</param>
/// <param name="Text">What was said, as plain text.</param>
public sealed record ConciergeLine(bool IsPerson, string Text);
