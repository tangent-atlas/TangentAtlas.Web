// <copyright file="NewPortfolioWrite.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using AtlasLedger.Model;

/// <summary>What the website writes for a new portfolio: the rows in one batch, then the Play Money deposit as one transaction.</summary>
public sealed record NewPortfolioWrite(Guid PortfolioId, Guid AccountId, LedgerScript Rows, TransactionMessage Deposit);
