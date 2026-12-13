// <copyright file="HoldingsEditWrite.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>What the website writes: rows for any new ticker, then what the account should hold (null if nothing changed).</summary>
public sealed record HoldingsEditWrite(LedgerScript Rows, HoldingsChangeRequest? Changes);
