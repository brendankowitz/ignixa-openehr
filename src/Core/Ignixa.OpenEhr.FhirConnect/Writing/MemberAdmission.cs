// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Checks publication identity, not general resource conformance. Registration of a cleanup claim is not admission.</summary>
internal sealed class MemberAdmission
{
    private MemberAdmission(JsonObject resource, string? version) => (Resource, Version) = (resource, version);

    public JsonObject Resource { get; }
    public string? Version { get; }

    public static bool AdmitMember(JsonObject resource, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues,
        BundleReferenceIntegrity.Entry? entry = null, Func<bool>? check = null, string? assignedId = null, JsonObject? wrapper = null)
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
            path = "Bundle.entry.resource.meta";
            if (resource.TryGetPropertyValue("meta", out var node))
            {
                if (node is not JsonObject meta || !ValidField(meta, "versionId", "id", origin)
                    || !ValidField(meta, "lastUpdated", "instant", origin))
                {
                    return Reject();
                }

                version = LocalReferenceIntegrity.StringField(meta, "versionId");
            }

            path = "Bundle.entry.fullUrl";
            if (wrapper is not null && !ValidElement(wrapper, "_fullUrl", origin))
            {
                return Reject();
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

    private static bool ValidField(JsonObject obj, string name, string type, FhirWriteOrigin origin, bool checkValue = true) =>
        (!checkValue || !obj.TryGetPropertyValue(name, out var value)
            || (value is JsonValue scalar && PrimitiveText.HasJsonKind(type, scalar) && PrimitiveText.IsLexicallyValid(type, scalar)))
        && ValidElement(obj, "_" + name, origin);

    private static bool ValidElement(JsonObject obj, string key, FhirWriteOrigin origin) =>
        !obj.TryGetPropertyValue(key, out var value) || (value is JsonObject element
            && JsonValueImporter.Import(element, WriteNode.CreateRoot(new WriteJournal(), "Element"), origin) is null && element.Count > 0);
}
