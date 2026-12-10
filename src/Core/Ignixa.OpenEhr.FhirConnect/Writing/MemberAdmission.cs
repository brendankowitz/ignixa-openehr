// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Checks publication identity, not general resource conformance. Registration of a cleanup claim is not admission.</summary>
internal sealed class MemberAdmission
{
    private MemberAdmission(JsonObject resource, string? version) => (Resource, Version) = (resource, version);

    public JsonObject Resource { get; }
    public string? Version { get; }

    public static bool AdmitMember(JsonObject resource, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues,
        BundleReferenceIntegrity.Entry? entry = null, Func<bool>? check = null, string? assignedId = null,
        bool contained = false)
    {
        var path = "Bundle.entry.resource";
        try
        {
            if (LocalReferenceIntegrity.StringField(resource, "resourceType") is not { } type || !R4Schema.IsConcreteResource(type))
            {
                return Reject();
            }

            path = type + ".id";
            if (!ValidField(resource, "id", "id", origin, checkValue: assignedId is null))
            {
                return Reject();
            }

            string? version = null;
            path = entry is null ? type + ".meta" : "Bundle.entry.resource.meta";
            if (resource.TryGetPropertyValue("meta", out var node))
            {
                if (node is not JsonObject meta)
                {
                    return Reject();
                }

                if (contained)
                {
                    OmitContainedVersions(resource, meta, type, origin, issues);
                }
                else
                {
                    if (!ValidField(meta, "versionId", "id", origin) || !ValidField(meta, "lastUpdated", "instant", origin))
                    {
                        return Reject();
                    }

                    version = LocalReferenceIntegrity.StringField(meta, "versionId");
                }
            }

            path = "Bundle.entry.resource";
            if (check is not null && !check())
            {
                return false;
            }

            entry?.Publish(new MemberAdmission(resource, version), origin);
            return true;
        }
        catch (ArgumentException)
        {
            // JsonObject materializes its dictionary lazily. Duplicate metadata is malformed, not absent.
            return Reject();
        }

        bool Reject()
        {
            issues.Add(WriteFailure.Schema("the resource has malformed identity metadata or duplicate members, so this member is omitted")
                .ToIssue(FhirConnectIssueSeverity.Warning, origin, path));
            return false;
        }
    }

    private static void OmitContainedVersions(JsonObject resource, JsonObject meta, string type, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues)
    {
        bool version, updated;
        try
        {
            version = meta.Remove("versionId") | meta.Remove("_versionId");
            updated = meta.Remove("lastUpdated") | meta.Remove("_lastUpdated");
        }
        catch (ArgumentException)
        {
            // Even repeated dom-4 fields are absent from the admitted identity. Preserve every other
            // property; a duplicate among the retained fields still fails ordinary member admission.
            var raw = JsonSerializer.SerializeToElement(meta);
            meta = [];
            version = updated = false;
            foreach (var field in raw.EnumerateObject())
            {
                switch (field.Name)
                {
                    case "versionId": case "_versionId": version = true; break;
                    case "lastUpdated": case "_lastUpdated": updated = true; break;
                    default: meta.Add(field.Name, JsonNode.Parse(field.Value.GetRawText())); break;
                }
            }

            resource["meta"] = meta;
        }

        if (version)
        {
            Report("versionId");
        }

        if (updated)
        {
            Report("lastUpdated");
        }

        if ((version || updated) && meta.Count == 0)
        {
            resource.Remove("meta");
        }

        void Report(string name) => issues.Add(WriteFailure.Schema($"FHIR forbids meta.{name} on a contained resource, so it is omitted")
            .ToIssue(FhirConnectIssueSeverity.Warning, origin, type + ".meta." + name));
    }

    private static bool ValidField(JsonObject obj, string name, string type, FhirWriteOrigin origin, bool checkValue = true) =>
        (!checkValue || !obj.TryGetPropertyValue(name, out var value)
            || (value is JsonValue scalar && PrimitiveText.HasJsonKind(type, scalar) && PrimitiveText.IsLexicallyValid(type, scalar)))
        && ValidElement(obj, "_" + name, origin);

    internal static bool ValidElement(JsonObject obj, string key, FhirWriteOrigin origin) =>
        !obj.TryGetPropertyValue(key, out var value) || (value is JsonObject element
            && JsonValueImporter.ImportPrimitiveElement(element, WriteNode.CreateRoot(new WriteJournal(), "Element"), origin, out var content) is null
            && content is not null && !HasEmptyArray(element));

    // Supplied metadata is released in its original form, not replaced with the canonical import.
    // A valid sibling must not hide an empty array that the importer skipped.
    private static bool HasEmptyArray(JsonNode? node) => node switch
    {
        JsonArray array => array.Count == 0 || array.Any(HasEmptyArray),
        JsonObject obj => obj.Any(property => HasEmptyArray(property.Value)),
        _ => false,
    };
}
