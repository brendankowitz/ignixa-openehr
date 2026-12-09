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
    private readonly bool _onlyQualifiers;
    private readonly bool _firstMeta;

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

        // Classify the token, not its tail: a selector the writer cannot parse must not erase Meta intent.
        var touchesMeta = MetaSegment().IsMatch(path);
        (_onlyQualifiers, _firstMeta, var extensionMeta) = ScanSteps(path);
        var mentionsSecurity = SecuritySegment().IsMatch(path);

        SecuritySite From(SecuritySite start) =>
            mentionsSecurity && (start == SecuritySite.Meta || _firstMeta) ? SecuritySite.Label :
            extensionMeta ? SecuritySite.Other : touchesMeta || start == SecuritySite.Meta ? SecuritySite.Meta :
            _onlyQualifiers ? start : SecuritySite.Other;

        (_fromOther, _fromRoot, _fromMeta) = (From(SecuritySite.Other), From(SecuritySite.Resource), From(SecuritySite.Meta));
    }

    // Load-time syntax validation follows the actual resource-root meta element, not a quoted word
    // or a Meta type argument. Relative writes below that element remain metadata across bindings.
    public SecuritySite SyntaxSite(SecuritySite resource, SecuritySite root)
    {
        var start = _unknownAnchor ? resource | root : _absolute ? resource : root;
        if ((start & SecuritySite.Meta) != 0 || (_firstMeta && (start & SecuritySite.Resource) != 0))
        {
            return SecuritySite.Meta;
        }

        return _onlyQualifiers ? start : SecuritySite.Other;
    }

    private static (bool OnlyQualifiers, bool FirstMeta, bool ExtensionMeta) ScanSteps(ReadOnlySpan<char> path)
    {
        bool onlyQualifiers = true, firstMeta = false, extension = false, extensionValue = false;
        while (!path.IsEmpty)
        {
            var length = FhirPathSpec.SegmentLength(path);
            var step = path[..length];
            if ((extension && step is "VALUEMETA") || (extensionValue && step is "AS(META)" or "AS(FHIR.META)" or "OFTYPE(META)" or "OFTYPE(FHIR.META)"))
            {
                return (false, firstMeta, true);
            }

            if (!step.IsEmpty && !step.StartsWith("AS(", StringComparison.Ordinal) && !step.StartsWith("OFTYPE(", StringComparison.Ordinal)
                && !step.StartsWith("WHERE(", StringComparison.Ordinal))
            {
                if (onlyQualifiers)
                {
                    firstMeta = step.StartsWith("META", StringComparison.Ordinal)
                        && (step.Length == 4 || !(char.IsAsciiLetterOrDigit(step[4]) || step[4] == '_'));
                }

                onlyQualifiers = false;
                extensionValue = extension && step is "VALUE";
                extension = step is "EXTENSION" or "MODIFIEREXTENSION";
            }

            path = length == path.Length ? [] : path[(length + 1)..];
        }

        return (onlyQualifiers, firstMeta, false);
    }

    // Work backwards: in which starting positions would this path end at one of the requested sites?
    public SecurityTargets Owners(SecuritySite sites)
    {
        var from = ((_fromOther & sites) != 0 ? SecuritySite.Other : 0)
            | ((_fromRoot & sites) != 0 ? SecuritySite.Resource : 0)
            | ((_fromMeta & sites) != 0 ? SecuritySite.Meta : 0)
            | ((sites & SecuritySite.Label) != 0 ? SecuritySite.Label : 0);
        return _unknownAnchor ? new(from, from, from, from) : _absolute ? new(from, 0) : new(0, from);
    }

    public static SecuritySite SiteOf(WriteNode node)
    {
        if (FhirTargetWriter.IsSecurityTarget(node))
        {
            return SecuritySite.Label;
        }

        for (var current = node; current.Parent is not null; current = current.Parent)
        {
            if (current is { Type: "Meta", Element.Name: "value", Parent.Type: "Extension" })
            {
                return SecuritySite.Other;
            }

            if (FhirTargetWriter.IsResourceMeta(current))
            {
                return SecuritySite.Meta;
            }
        }

        return node.Parent is null ? SecuritySite.Resource : SecuritySite.Other;
    }

    [GeneratedRegex(@"\bMETA\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex MetaSegment();

    [GeneratedRegex(@"\bSECURITY\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SecuritySegment();
}
