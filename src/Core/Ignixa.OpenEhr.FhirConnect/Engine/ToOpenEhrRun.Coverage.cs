// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Loss accounting: source coverage (<see cref="SourceCoverage"/>) and classifying metadata. A composition has no place
/// for a FHIR security label, so a labelled source must not be copied without it, nor influence what is (see
/// <see cref="SourceProtection"/>): content owned by a protected resource is not converted at all, and a read that
/// looks inside one, or would follow a reference one holds, fails closed in the reader, so a filter or a dereference
/// over protected data cannot decide a match, a condition or a constant outside it. Each protected resource is
/// reported once (<c>resource-withheld</c>, Unmapped) before anything of it reaches the plan, and is not reported again
/// as uncovered.
/// </summary>
internal sealed partial class ToOpenEhrRun
{
    private readonly SourceCoverage _coverage = new();

    private void Consume(SourceElement element) => _coverage.Consume(element.Element.Location);

    /// <summary>Whether <paramref name="element"/> belongs to a protected resource; the first time, it is reported.</summary>
    private bool Withheld(SourceElement element, SourceReadOrigin origin)
    {
        if (_source.Protection?.Protecting(element.Owner) is not { } protecting)
        {
            return false;
        }

        _source.ReportWithheld(protecting, origin);
        return true;
    }

    /// <summary>
    /// Whether any of <paramref name="elements"/>, the items of one query result, is protected. A result is evidence of
    /// presence, alignment or dispatch as a whole, so a protected item refuses its use as a whole; each protecting
    /// resource is reported (once, positioned, value-free).
    /// </summary>
    private bool AnyWithheld(IEnumerable<SourceElement> elements, SourceReadOrigin origin)
    {
        var any = false;
        foreach (var element in elements)
        {
            any |= Withheld(element, origin);
        }

        return any;
    }

    private void ReportCoverage()
    {
        foreach (var withheld in _source.WithheldResources)
        {
            _coverage.Consume(withheld.ViewPath);
        }

        _coverage.Report(_source.Root.Owner, _source.DiagnosticPath, Diagnostics);
    }
}