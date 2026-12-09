// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

internal sealed record CommittedSecurityLabel(JsonNode? Coding, FhirWriteOrigin Origin)
{
    // Supplied JSON, unlike the writer's tree, is itself mutated by the integrity pass.
    public static IReadOnlyList<CommittedSecurityLabel> Snapshot(JsonObject owner, FhirWriteOrigin origin) =>
        owner["meta"] is not JsonObject meta || !meta.TryGetPropertyValue("security", out var value) ? [] :
        value is JsonArray labels ? [.. labels.Select(c => new CommittedSecurityLabel(c?.DeepClone(), origin))] : [new(null, origin)];

    public static bool Preserved(JsonObject owner, IEnumerable<CommittedSecurityLabel> committed, ICollection<FhirConnectIssue> issues)
    {
        var actual = (owner["meta"] as JsonObject)?["security"] as JsonArray;
        var index = 0;
        // Final pruning can delete or empty a Coding, but does not insert or reorder them. Check each
        // occurrence in order, not just the count, the (system, code) key, or a surviving sibling.
        foreach (var label in committed)
        {
            if (label.Coding is not JsonObject coding || !HasContent(coding) || actual is null || index >= actual.Count
                || !JsonNode.DeepEquals(coding, actual[index]))
            {
                return ReportMissing(owner, label.Origin, issues);
            }

            index++;
        }

        return true;
    }

    public static bool ReportMissing(JsonObject owner, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues)
    {
        var type = owner["resourceType"] is JsonValue rt && rt.TryGetValue<string>(out var name) && R4Schema.IsConcreteResource(name) ? name : "Resource";
        issues.Add(new WriteFailure(FhirConnectIssueCodes.ResourceWithheld, "a committed security label was not preserved; resource withheld")
            .ToIssue(FhirConnectIssueSeverity.Warning, origin, type + ".meta.security"));
        return false;
    }

    public static bool HasContent(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Any(property => HasContent(property.Value)),
        JsonArray array => array.Any(HasContent),
        JsonValue scalar => !scalar.TryGetValue<string>(out var text) || !string.IsNullOrEmpty(text),
        _ => false,
    };
}
