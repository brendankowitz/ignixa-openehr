// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>One selected security-bearing write. Any exit before completion withholds its owning resource.</summary>
internal sealed class SecurityWrite : IDisposable
{
    private readonly WriterPosition _anchor;
    private readonly FhirWriteOrigin _origin;
    private readonly string _path;
    private bool _completed;

    private SecurityWrite(WriterPosition anchor, FhirWriteOrigin origin, string path) =>
        (_anchor, _origin, _path) = (anchor, origin, path);

    public static SecurityWrite? Begin(string? raw, MappingScope scope, bool wholeValue, string mapping, SourceLocation location, string source)
    {
        // Inspect only the anchor and leading element names. A malformed suffix must not erase the write's intent.
        var path = raw.AsSpan().Trim();
        var anchor = scope.FhirRoot;
        if (path.StartsWith('$'))
        {
            var dot = path.IndexOf('.');
            var variable = dot < 0 ? path : path[..dot];
            if (variable.Equals("$resource", StringComparison.OrdinalIgnoreCase))
            {
                anchor = scope.Resource;
            }
            else if (!variable.Equals("$fhirRoot", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            path = dot < 0 ? [] : path[(dot + 1)..];
        }

        if (anchor is not WriterPosition position || !Classifies(position.Target.Node, path, wholeValue))
        {
            return null;
        }

        var target = path.IsEmpty ? position.PathText : $"{position.PathText}.{path}";
        return new SecurityWrite(position, new FhirWriteOrigin($"mapping '{mapping}'", location, mapping, source), target);
    }

    private static bool Classifies(WriteNode start, ReadOnlySpan<char> path, bool wholeValue)
    {
        if (FhirTargetWriter.IsSecurityTarget(start))
        {
            return true;
        }

        var atMeta = FhirTargetWriter.IsResourceMeta(start);
        if (start.Parent is not null && !atMeta)
        {
            return false;
        }

        while (!path.IsEmpty)
        {
            var length = FhirPathSpec.SegmentLength(path);
            var token = path[..length].Trim();
            path = length == path.Length ? [] : path[(length + 1)..];
            if (token.IsEmpty || token.StartsWith("as(", StringComparison.Ordinal) || token.StartsWith("ofType(", StringComparison.Ordinal))
            {
                continue;
            }

            if (token.StartsWith("where(", StringComparison.Ordinal))
            {
                if (atMeta && StartsWithElement(token["where(".Length..].TrimStart(), "security"))
                {
                    return true;
                }

                continue;
            }

            if (atMeta)
            {
                return StartsWithElement(token, "security");
            }

            if (!StartsWithElement(token, "meta"))
            {
                return false;
            }

            atMeta = true;
        }

        // Binding a resource for nested mappings is not itself a whole-resource value write.
        return atMeta || wholeValue;

        static bool StartsWithElement(ReadOnlySpan<char> token, string name) =>
            token.StartsWith(name, StringComparison.Ordinal) && (token.Length == name.Length
                || !(char.IsAsciiLetterOrDigit(token[name.Length]) || token[name.Length] == '_'));
    }

    public void Complete() => _completed = true;

    // Without a bound parent handle, classify the entry in the enclosing frame. An absolute $resource entry
    // still targets that resource even when the parent could not resolve; never perform a write via this fallback.
    public static string RelativeToRefusedParent(string? parent, string entry)
    {
        const string Root = "$fhirRoot";
        if (entry.Equals(Root, StringComparison.OrdinalIgnoreCase))
        {
            return parent ?? string.Empty;
        }

        if (entry.StartsWith(Root + ".", StringComparison.OrdinalIgnoreCase))
        {
            entry = entry[(Root.Length + 1)..];
        }
        else if (entry.StartsWith('$'))
        {
            return entry;
        }

        return string.IsNullOrEmpty(parent) ? entry : parent + "." + entry;
    }

    public void Dispose()
    {
        if (!_completed)
        {
            _anchor.Writer.Withhold(_anchor.Target.Node, _origin, _path);
        }
    }

    // The writer accepts empty complex objects as no-ops. For a selected label that is not a successful write;
    // nor is importing one Coding from an array and silently ignoring another. Inspect only writer-validated JSON.
    public static bool AllLabelsWritten(FhirWriteTarget target, JsonNode value)
    {
        if (!HasContent(value))
        {
            return false;
        }

        var meta = target.Node.Parent is null ? value["meta"] : FhirTargetWriter.IsResourceMeta(target.Node) ? value : null;
        return meta?["security"] is not JsonArray labels || (labels.Count != 0 && labels.All(HasContent));

        static bool HasContent(JsonNode? node) => node switch
        {
            JsonObject obj => obj.Any(property => HasContent(property.Value)),
            JsonArray array => array.Any(HasContent),
            JsonValue scalar => !scalar.TryGetValue<string>(out var text) || !string.IsNullOrEmpty(text),
            _ => false,
        };
    }
}
