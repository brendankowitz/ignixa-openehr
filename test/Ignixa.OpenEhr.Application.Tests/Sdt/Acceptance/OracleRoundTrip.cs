// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// One accepted EHRbase fixture (a case's FLAT or STRUCTURED readback) committed through the server and read back: the
/// posted wire, the create's warnings and version uid, our canonical JSON readback beside EHRbase's (both typed, see
/// <see cref="CanonicalComparer.Typed"/>) and their differences, the canonical XML readback, the readback of the FLAT and
/// STRUCTURED answers each committed again, and the warnings of each read.
/// </summary>
public sealed class OracleRoundTrip
{
    public required OracleCompositionCase Case { get; init; }

    public required SdtShape Shape { get; init; }

    public required IReadOnlyList<OracleWireField> WireFields { get; init; }

    /// <summary>Gets the warnings of the create.</summary>
    public required ImmutableArray<SdtWarningCount> CreateWarnings { get; init; }

    /// <summary>Gets the generator warnings of the tenant's web template of the case's template.</summary>
    public required ImmutableArray<SdtWarningCount> WebTemplateWarnings { get; init; }

    /// <summary>Gets the warnings of the four reads, by output (<c>json</c>, <c>xml</c>, <c>flat</c>, <c>structured</c>).</summary>
    public required IReadOnlyDictionary<string, ImmutableArray<SdtWarningCount>> ReadWarnings { get; init; }

    public required string VersionUid { get; init; }

    public required JsonObject Ours { get; init; }

    public required JsonObject Oracle { get; init; }

    /// <summary>Gets the canonical XML readback, as typed canonical JSON.</summary>
    public required JsonObject OursFromXml { get; init; }

    /// <summary>Gets the canonical readback of the FLAT answer, committed as a new composition.</summary>
    public required JsonObject FlatReread { get; init; }

    /// <summary>Gets the canonical readback of the STRUCTURED answer, committed as a new composition.</summary>
    public required JsonObject StructuredReread { get; init; }

    public required IReadOnlyList<CanonicalDifference> Differences { get; init; }

    /// <summary>Gets the scope of the pinned counts, such as <c>A/flat</c>.</summary>
    public string Scope => Case.Stack + "/" + (Shape == SdtShape.Flat ? "flat" : "structured");

    /// <summary>Returns <see langword="true"/> when no wire field's string value is <paramref name="text"/>.</summary>
    public bool WireLacksText(string text) => !WireFields.Any(f => f.Text == text);

    /// <summary>Returns <see langword="true"/> when no wire key contains <paramref name="part"/>.</summary>
    public bool WireLacksKeyPart(string part) => !WireFields.Any(f => f.Key.Contains(part, StringComparison.Ordinal));

    /// <summary>Returns <see langword="true"/> when the create warned <paramref name="code"/> at least once.</summary>
    public bool CreateWarned(string code) => CreateWarnings.Any(w => w.Code == code && w.Count > 0);

    public override string ToString() => $"{Case} {Shape}";
}
