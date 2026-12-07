// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>An <c>fhirCondition</c> or <c>openehrCondition</c>.</summary>
/// <param name="TargetRoot">The element the condition filters (<c>targetRoot</c>).</param>
/// <param name="TargetAttributes">From <c>targetAttribute</c> or <c>targetAttributes</c>; empty when absent.</param>
/// <param name="Operator">The operator.</param>
/// <param name="Criteria">From <c>criteria</c> or <c>criterias</c>, as text; empty for <c>empty</c> and <c>not empty</c>.</param>
/// <param name="Identifying">The <c>identifying</c> flag; false when absent.</param>
/// <param name="Location">The position of the condition key.</param>
public sealed record MappingCondition(
    string TargetRoot,
    IReadOnlyList<string> TargetAttributes,
    ConditionOperator Operator,
    IReadOnlyList<string> Criteria,
    bool Identifying,
    SourceLocation Location)
{
    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<string> TargetAttributes { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(TargetAttributes);

    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<string> Criteria { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Criteria);
}
