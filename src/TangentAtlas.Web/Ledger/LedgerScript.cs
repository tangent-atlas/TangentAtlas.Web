// <copyright file="LedgerScript.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>A script of rows for the ledger's batch endpoint: applied in one transaction, all or nothing.</summary>
public sealed record LedgerScript(IReadOnlyList<LedgerScriptOperation> Operations);
