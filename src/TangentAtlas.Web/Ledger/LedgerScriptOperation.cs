// <copyright file="LedgerScriptOperation.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>One operation: a row to insert (its key supplied here, as every key is), an update by key, or a delete by key
/// with the version the row was read at.</summary>
public sealed record LedgerScriptOperation(
    string Action,
    string Table,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Row,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Key = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? RowVersion = null);
