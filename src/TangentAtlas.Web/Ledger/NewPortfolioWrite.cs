// <copyright file="NewPortfolioWrite.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>What the website writes for a new portfolio: its rows, in one batch.</summary>
public sealed record NewPortfolioWrite(Guid PortfolioId, LedgerScript Rows);
