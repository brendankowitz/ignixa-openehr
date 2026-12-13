// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Loss accounting: source coverage (<see cref="SourceCoverage"/>) and classifying metadata. A composition has no place
/// for a FHIR security label, so a labelled source must not be copied without it: content owned by a resource that
/// carries <c>meta.security</c>, or by a resource inside one (an entry of a labelled Bundle, an embedded resource of a
/// labelled owner), or by a resource whose contained resources carry one (dom-5 lifts them to it), is not converted at
/// all. Each such resource is reported once (<c>resource-withheld</c>, Unmapped) before anything of it is read into the
/// plan, and is not reported again as uncovered.
/// </summary>
internal sealed partial class ToOpenEhrRun
{
    private const string WithheldMessage = "the resource carries a security label, which a composition cannot carry, so none of its content is converted";

    private readonly SourceCoverage _coverage = new();
    private readonly Dictionary<SourceResource, bool> _labelled = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SourceResource> _withheld = new(ReferenceEqualityComparer.Instance);

    private void Consume(SourceElement element) => _coverage.Consume(element.Element.Location);

    /// <summary>Whether <paramref name="element"/> belongs to a labelled resource (see the type remarks); the first time, it is reported.</summary>
    private bool Withheld(SourceElement element, SourceReadOrigin origin)
    {
        for (var resource = element.Owner; resource is not null; resource = resource.Parent)
        {
            if (!Labelled(resource))
            {
                continue;
            }

            if (_withheld.Add(resource))
            {
                _coverage.Consume(resource.ViewPath);
                Diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.ResourceWithheld, WithheldMessage, _source.DiagnosticPath(resource.ViewPath), Fidelity.Unmapped, origin);
            }

            return true;
        }

        return false;
    }

    // Its own meta.security, or one of a resource it contains (contained nesting is bounded by the source depth).
    private bool Labelled(SourceResource resource)
    {
        if (!_labelled.TryGetValue(resource, out var labelled))
        {
            labelled = resource.Json["meta"]?["security"] is JsonArray { Count: > 0 } || resource.Contained.Any(Labelled);
            _labelled[resource] = labelled;
        }

        return labelled;
    }

    private void ReportCoverage() => _coverage.Report(_source.Root.Owner, _source.DiagnosticPath, Diagnostics);
}
