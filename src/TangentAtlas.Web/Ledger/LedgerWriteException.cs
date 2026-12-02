// <copyright file="LedgerWriteException.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>The ledger didn't take a change (or the website wouldn't send it); the message is for the person.</summary>
public sealed class LedgerWriteException(string message, Exception? inner = null) : Exception(message, inner);
