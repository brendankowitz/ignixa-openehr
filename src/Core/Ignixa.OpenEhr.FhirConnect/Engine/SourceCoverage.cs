// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Source coverage of one FHIR → openEHR conversion: which admitted source content a mapping consumed (a converted value
/// with its whole fragment, a followed reference, primitive condition evidence, a resource withheld whole), and,
/// at the end, a positioned <c>unmapped-source</c> warning (Lossy) for content nothing consumed, at the highest wholly
/// unused node (an unused entry or resource is one warning). Matching a parent, or iterating it under <c>NONE</c>, does
/// not consume its children. Identity and versioning metadata (<c>resourceType</c>, <c>id</c>, <c>meta</c>, a Bundle's
/// <c>type</c>, an entry's <c>fullUrl</c>, <c>request</c>, <c>response</c> and <c>search</c>) and a primitive's
/// <c>_</c> sibling (it follows its value) are intentionally unconsumed. At most <see cref="MaxIssues"/> warnings are
/// listed, then one summary. The work is linear in the admitted source, which admission bounds (65,536 values).
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe.</remarks>
internal sealed class SourceCoverage
{
    /// <summary>The most <c>unmapped-source</c> warnings one conversion lists before its summary.</summary>
    public const int MaxIssues = 64;

    private const string Message = "the source holds content that no mapping converted";
    private const string SummaryMessage = "more source content than is listed was not converted";

    private static readonly HashSet<string> ResourceMetadata = new(["resourceType", "id", "meta"], StringComparer.Ordinal);
    private static readonly HashSet<string> EntryMetadata = new(["fullUrl", "request", "response", "search"], StringComparer.Ordinal);

    private readonly HashSet<string> _consumed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ancestors = new(StringComparer.Ordinal);
    private int _reported;

    /// <summary>Marks the element at a view location, and everything below it, as consumed.</summary>
    public void Consume(string location)
    {
        if (!_consumed.Add(location))
        {
            return;
        }

        // Longest ancestor first: once one is known, all of its own ancestors are too.
        for (var i = location.Length - 1; i > 0; i--)
        {
            if (location[i] is '.' or '[' && !_ancestors.Add(location[..i]))
            {
                return;
            }
        }
    }

    /// <summary>Reports the unconsumed content of the source rooted at <paramref name="root"/> (see the type remarks).</summary>
    public void Report(SourceResource root, Func<string, string> diagnosticPath, SourceDiagnostics diagnostics)
    {
        Visit(root.Json, root.ViewPath, entry: false);
        if (_reported > MaxIssues)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnmappedSource, SummaryMessage, null, Fidelity.Lossy);
        }

        void Visit(JsonNode? node, string path, bool entry)
        {
            if (node is null || _consumed.Contains(path))
            {
                return;
            }

            if (!_ancestors.Contains(path))
            {
                if (HasContent(node, entry) && ++_reported <= MaxIssues)
                {
                    diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnmappedSource, Message, diagnosticPath(path), Fidelity.Lossy);
                }

                return;
            }

            switch (node)
            {
                case JsonObject members:
                    foreach (var (name, value, childEntry) in Reportable(members, entry))
                    {
                        Visit(value, $"{path}.{name}", childEntry);
                    }

                    break;
                case JsonArray items:
                    for (var i = 0; i < items.Count; i++)
                    {
                        Visit(items[i], $"{path}[{i}]", entry);
                    }

                    break;
            }
        }
    }

    // Whether a wholly unused node holds anything besides intentionally unconsumed metadata.
    private static bool HasContent(JsonNode? node, bool entry) => node switch
    {
        JsonObject members => Reportable(members, entry).Any(member => HasContent(member.Value, member.Entry)),
        JsonArray items => items.Any(item => HasContent(item, entry)),
        _ => node is not null,
    };

    // The members of an object that coverage reports, with whether each is a Bundle's entry list.
    private static IEnumerable<(string Name, JsonNode? Value, bool Entry)> Reportable(JsonObject members, bool entry)
    {
        var resource = members["resourceType"] is JsonValue type && type.GetValueKind() == System.Text.Json.JsonValueKind.String;
        var bundle = resource && members["resourceType"]!.GetValue<string>() == "Bundle";
        foreach (var (name, value) in members)
        {
            if (!name.StartsWith('_', StringComparison.Ordinal) && !(resource && ResourceMetadata.Contains(name)) && !(bundle && name == "type") && !(entry && EntryMetadata.Contains(name)))
            {
                yield return (name, value, bundle && name == "entry");
            }
        }
    }
}
