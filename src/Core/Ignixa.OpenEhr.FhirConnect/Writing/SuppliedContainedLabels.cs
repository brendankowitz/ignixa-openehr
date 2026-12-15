// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// R4 dom-5 for supplied JSON: as the writer does, a contained resource's <c>meta.security</c> Codings move whole to the
/// resource that contains them, so they keep protecting the data that ships with it. Runs on the private copy before
/// the owner's labels are snapshot, so the final label check covers the moved Codings too.
/// </summary>
internal static class SuppliedContainedLabels
{
    private static readonly WriteFailure Moved = WriteFailure.Schema("the contained meta.security label was moved to the container's meta.security");

    /// <summary>Moves the labels; returns false, with an issue, when one cannot be moved whole and the owner must be withheld.</summary>
    /// <exception cref="ArgumentException">A visited object has duplicate members; the caller's admission rejects the owner.</exception>
    public static bool Lift(JsonObject owner, string ownerType, FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues)
    {
        List<JsonObject> lifted = [];

        // FHIR does not nest contained resources, but supplied JSON may: their labels protect the same owner.
        // The input is already bounded in depth, and each contained resource is visited once.
        Stack<JsonObject> pending = new([owner]);
        while (pending.TryPop(out var resource))
        {
            if (resource["contained"] is not JsonArray contained)
            {
                continue;
            }

            foreach (var child in contained.OfType<JsonObject>().Reverse())
            {
                pending.Push(child);
            }

            foreach (var child in contained.OfType<JsonObject>())
            {
                if (child["meta"] is not JsonObject meta)
                {
                    continue;
                }

                var childType = LocalReferenceIntegrity.StringField(child, "resourceType") is { } name && R4Schema.IsConcreteResource(name) ? name : "Resource";
                JsonNode? security;
                try
                {
                    if (!meta.TryGetPropertyValue("security", out security))
                    {
                        continue;
                    }
                }
                catch (ArgumentException)
                {
                    // Duplicate meta members, which dom-4 cleanup may yet resolve if they are only versions. A label
                    // among them cannot be moved whole without choosing an occurrence, so it withholds the owner.
                    if (JsonSerializer.SerializeToElement(meta).EnumerateObject().Any(member => member.NameEquals("security")))
                    {
                        return Refuse(childType);
                    }

                    continue;
                }

                if (security is not JsonArray codings || codings.Any(coding => coding is not JsonObject))
                {
                    return Refuse(childType);
                }

                // A Bundle resolves its own References in its own namespace first, where it may withhold the target.
                // Moved to the owner, such a Reference would resolve in the owner's namespace: dangling, or bound to an
                // unrelated entry. Other contained resources already resolve in the owner's namespace.
                if (childType == "Bundle" && codings.Any(HoldsReference))
                {
                    return Refuse(childType, "a contained Bundle's meta.security label holds a Reference resolved in that Bundle, so it cannot move to its container; resource withheld");
                }

                foreach (var coding in codings)
                {
                    lifted.Add((JsonObject)coding!.DeepClone());
                    issues.Add(Moved.ToIssue(FhirConnectIssueSeverity.Warning, origin, childType + ".meta.security"));
                }

                meta.Remove("security");
                if (meta.Count == 0)
                {
                    child.Remove("meta");
                }
            }
        }

        if (lifted.Count == 0)
        {
            return true;
        }

        if (!owner.TryGetPropertyValue("meta", out var ownerMeta))
        {
            // Meta follows resourceType and id, as R4 orders them.
            ownerMeta = new JsonObject();
            owner.Insert(owner.IndexOf("id") is var id and >= 0 ? id + 1 : owner.IndexOf("resourceType") + 1, "meta", ownerMeta);
        }

        if (ownerMeta is not JsonObject targetMeta)
        {
            return Refuse(ownerType); // Admission rejects a malformed meta anyway; nothing may be released.
        }

        if (!targetMeta.TryGetPropertyValue("security", out var existing))
        {
            existing = new JsonArray();
            var tag = targetMeta.IndexOf("tag");
            targetMeta.Insert(tag >= 0 ? tag : targetMeta.Count, "security", existing);
        }

        if (existing is not JsonArray labels)
        {
            return Refuse(ownerType);
        }

        // Only an entirely equal Coding is a duplicate; one that differs in any member is kept whole beside it. As in the
        // writer's lift, the serialized text only finds candidates and equality is confirmed in full, so the work stays
        // linear: a text collision keeps both Codings, never loses one.
        Dictionary<string, List<JsonNode?>> kept = new(StringComparer.Ordinal);
        foreach (var label in labels)
        {
            Candidates(label).Add(label);
        }

        foreach (var coding in lifted)
        {
            var candidates = Candidates(coding);
            if (!candidates.Any(label => JsonNode.DeepEquals(label, coding)))
            {
                candidates.Add(coding);
                labels.Add(coding);
            }
        }

        return true;

        List<JsonNode?> Candidates(JsonNode? coding)
        {
            var text = coding?.ToJsonString() ?? "null";
            if (!kept.TryGetValue(text, out var candidates))
            {
                kept.Add(text, candidates = []);
            }

            return candidates;
        }

        bool Refuse(string type, string message = "a contained meta.security label cannot be moved whole to its container; resource withheld")
        {
            issues.Add(new WriteFailure(FhirConnectIssueCodes.ResourceWithheld, message)
                .ToIssue(FhirConnectIssueSeverity.Warning, origin, type + ".meta.security"));
            return false;
        }

        // Conservative: any member named reference, at any depth (an Extension's valueReference, primitive metadata).
        static bool HoldsReference(JsonNode? coding)
        {
            Stack<JsonNode?> pending = new([coding]);
            while (pending.TryPop(out var node))
            {
                if (node is JsonObject json)
                {
                    foreach (var (name, value) in json)
                    {
                        if (name == "reference")
                        {
                            return true;
                        }

                        pending.Push(value);
                    }
                }
                else if (node is JsonArray array)
                {
                    foreach (var item in array)
                    {
                        pending.Push(item);
                    }
                }
            }

            return false;
        }
    }
}
