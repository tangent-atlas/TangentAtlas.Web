// <copyright file="OpeningBalanceException.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// A new account was added, but its opening balance wasn't taken (its broker didn't answer).  Sending the same balance again
/// finishes it; adding the account again would make a second one.
/// </summary>
public sealed class OpeningBalanceException(string message, NewAccountWrite write, Exception inner) : LedgerWriteException(message, inner)
{
    /// <summary>Gets the account as it was written, and the balance still to be taken.</summary>
    public NewAccountWrite Write => write;
}
