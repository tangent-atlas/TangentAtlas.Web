// <copyright file="NewAccountWrite.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>What the website writes for a new account: its rows in one batch, then its opening balance (if any).</summary>
public sealed record NewAccountWrite(Guid AccountId, LedgerScript Rows, OpeningBalanceRequest? Balance);
