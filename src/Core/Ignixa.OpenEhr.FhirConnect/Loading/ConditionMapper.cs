// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Types <c>fhirCondition</c>/<c>openehrCondition</c> blocks. Conditions inside manual items are not
/// covered by the pinned schema, so keys, operators and criteria are validated here for every condition.
/// </summary>
internal sealed class ConditionMapper(IssueCollector issues, JsonFieldReader fields)
{
    private static readonly HashSet<string> ConditionKeys = new(StringComparer.Ordinal)
    {
        "targetRoot", "targetAttribute", "targetAttributes", "operator", "criteria", "criterias", "identifying",
    };

    /// <summary>Types <paramref name="obj"/>[<paramref name="key"/>]; null when absent or invalid (invalid is reported).</summary>
    public MappingCondition? Map(JsonObject obj, string pointer, string key)
    {
        var condition = fields.Object(obj, pointer, key);
        if (condition is null)
        {
            return null;
        }

        var conditionPointer = JsonPointerText.Append(pointer, key);
        fields.RejectUnknownKeys(condition, conditionPointer, ConditionKeys);
        var targetRoot = fields.String(condition, conditionPointer, "targetRoot", required: true);
        var (targetAttributes, _) = SingleOrList(condition, conditionPointer, "targetAttribute", "targetAttributes", textOfAnyScalar: false);
        var operatorText = fields.String(condition, conditionPointer, "operator", required: true);
        var op = operatorText is null ? null : Operator(operatorText, conditionPointer);

        // Criteria are read as text of any scalar. On mapping and preprocessor conditions the pinned schema is
        // authoritative and has already required a string for the singular 'criteria'; manual-item conditions
        // are outside the schema, so a numeric criterion such as 524 is accepted there as "524".
        var (criteria, criteriaKey) = SingleOrList(condition, conditionPointer, "criteria", "criterias", textOfAnyScalar: true);
        var identifying = fields.Boolean(condition, conditionPointer, "identifying") ?? false;

        if (op is ConditionOperator.Empty or ConditionOperator.NotEmpty && criteriaKey is not null)
        {
            issues.Warning(
                FhirConnectIssueCodes.InvalidValue,
                JsonPointerText.Append(conditionPointer, criteriaKey),
                $"'{criteriaKey}' is ignored for the '{operatorText}' operator");
            criteria = [];
        }
        else if (op is ConditionOperator.OneOf or ConditionOperator.NotOf or ConditionOperator.Type && criteriaKey is null)
        {
            issues.Fatal(FhirConnectIssueCodes.MissingKey, conditionPointer, $"the '{operatorText}' operator requires 'criteria' or 'criterias'");
        }
        else if (op is ConditionOperator.OneOf or ConditionOperator.NotOf or ConditionOperator.Type && condition[criteriaKey!] is JsonArray { Count: 0 })
        {
            // An empty list satisfies key presence but leaves the operator without operands.
            issues.Fatal(
                FhirConnectIssueCodes.InvalidValue,
                JsonPointerText.Append(conditionPointer, criteriaKey!),
                $"the '{operatorText}' operator requires at least one criterion");
        }

        return targetRoot is null || op is null
            ? null
            : new MappingCondition(targetRoot, targetAttributes, op.Value, criteria, identifying, issues.Locate(conditionPointer));
    }

    private ConditionOperator? Operator(string text, string conditionPointer)
    {
        if (ModelTerms.TryOperator(text, out var op))
        {
            return op;
        }

        issues.Fatal(
            FhirConnectIssueCodes.InvalidValue,
            JsonPointerText.Append(conditionPointer, "operator"),
            $"unknown operator '{MessageText.Excerpt(text)}'; expected one of, not of, empty, not empty or type");
        return null;
    }

    /// <summary>Reads a value given either as <paramref name="singleKey"/> (one value) or <paramref name="listKey"/> (a list), never both.</summary>
    /// <returns>The values (empty when neither key is present) and the key that supplied them.</returns>
    private (IReadOnlyList<string> Values, string? Key) SingleOrList(JsonObject condition, string pointer, string singleKey, string listKey, bool textOfAnyScalar)
    {
        var hasSingle = condition[singleKey] is not null;
        var hasList = condition[listKey] is not null;
        if (hasSingle && hasList)
        {
            issues.Fatal(FhirConnectIssueCodes.InvalidValue, JsonPointerText.Append(pointer, listKey), $"'{singleKey}' and '{listKey}' are mutually exclusive");
            return ([], null);
        }

        if (hasList)
        {
            return (textOfAnyScalar ? fields.ScalarTextList(condition, pointer, listKey) : fields.StringList(condition, pointer, listKey), listKey);
        }

        if (!hasSingle)
        {
            return ([], null);
        }

        var single = textOfAnyScalar ? fields.ScalarText(condition, pointer, singleKey) : fields.String(condition, pointer, singleKey);
        return (single is null ? [] : [single], singleKey);
    }
}
