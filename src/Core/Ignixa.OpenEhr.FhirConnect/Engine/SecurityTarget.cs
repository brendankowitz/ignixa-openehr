// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Lexical intent, not path validation. Removing whitespace here must never make the actual writer accept a path.</summary>
internal sealed partial class SecurityTarget
{
    private readonly bool _absolute;
    private readonly bool _unknownAnchor;
    private readonly SecuritySite _fromOther;
    private readonly SecuritySite _fromRoot;
    private readonly SecuritySite _fromMeta;
    private readonly SecuritySite _fromLabel;

    public SecurityTarget(string? text)
    {
        var path = string.Concat((text ?? "").Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        var dot = path.IndexOf('.', StringComparison.Ordinal);
        var anchor = dot < 0 ? path : path[..dot];
        _absolute = anchor == "$RESOURCE";
        _unknownAnchor = (anchor.StartsWith('$') || anchor.StartsWith('%')) && !_absolute && anchor != "$FHIRROOT";
        if (_absolute || _unknownAnchor || anchor == "$FHIRROOT")
        {
            path = dot < 0 ? string.Empty : path[(dot + 1)..];
        }

        // A clear extension value cast names a datatype, not the resource's metadata.
        path = ExtensionMeta().Replace(path, "EXTENSION.VALUEMETA");

        var meta = MetaSegment().Match(path);
        var containsSecurity = SecuritySegment().IsMatch(path);
        var entersLabel = containsSecurity && meta.Success && SecuritySegment().IsMatch(path, meta.Index + meta.Length);
        var lastElement = LastElement(path);
        var wholeMeta = lastElement.Equals("META", StringComparison.Ordinal);
        var onlyQualifiers = lastElement.IsEmpty;

        SecuritySite From(SecuritySite start) =>
            start == SecuritySite.Label || entersLabel || (start == SecuritySite.Meta && containsSecurity) ? SecuritySite.Label :
            wholeMeta ? SecuritySite.Meta : onlyQualifiers ? start : SecuritySite.Other;

        (_fromOther, _fromRoot, _fromMeta, _fromLabel) = (From(SecuritySite.Other), From(SecuritySite.Resource), From(SecuritySite.Meta), From(SecuritySite.Label));
    }

    private static ReadOnlySpan<char> LastElement(ReadOnlySpan<char> path)
    {
        ReadOnlySpan<char> last = [];
        while (!path.IsEmpty)
        {
            var length = FhirPathSpec.SegmentLength(path);
            var step = path[..length];
            if (!step.IsEmpty && !step.StartsWith("AS(", StringComparison.Ordinal) && !step.StartsWith("OFTYPE(", StringComparison.Ordinal)
                && !step.StartsWith("WHERE(", StringComparison.Ordinal))
            {
                last = step;
            }

            path = length == path.Length ? [] : path[(length + 1)..];
        }

        return last;
    }

    // Work backwards: in which starting positions would this path end at one of the requested sites?
    public SecurityTargets Owners(SecuritySite sites)
    {
        var from = ((_fromOther & sites) != 0 ? SecuritySite.Other : 0)
            | ((_fromRoot & sites) != 0 ? SecuritySite.Resource : 0)
            | ((_fromMeta & sites) != 0 ? SecuritySite.Meta : 0)
            | ((_fromLabel & sites) != 0 ? SecuritySite.Label : 0);
        return _unknownAnchor ? new(from, from, from, from) : _absolute ? new(from, 0) : new(0, from);
    }

    public static SecuritySite SiteOf(WriteNode node) => FhirTargetWriter.IsSecurityTarget(node) ? SecuritySite.Label :
        FhirTargetWriter.IsResourceMeta(node) ? SecuritySite.Meta : node.Parent is null ? SecuritySite.Resource : SecuritySite.Other;

    [GeneratedRegex(@"\bMETA\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex MetaSegment();

    [GeneratedRegex(@"\bSECURITY\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SecuritySegment();

    [GeneratedRegex(@"\b(?:MODIFIEREXTENSION|EXTENSION)(?:\.(?:WHERE|AS|OFTYPE)\([^()]*\))*\.VALUE\.(?:AS|OFTYPE)\((?:FHIR\.)?META\)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ExtensionMeta();
}
