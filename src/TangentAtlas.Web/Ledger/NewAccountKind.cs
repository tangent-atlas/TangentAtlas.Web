// <copyright file="NewAccountKind.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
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
