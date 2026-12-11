// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The issues of one source read, in the order they were found, and the worst fidelity they imply. Every message is a
/// fixed text and every path is built from R4 schema names and numeric indices, so no supplied text reaches them.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe.</remarks>
internal sealed class SourceDiagnostics
{
    private readonly List<FhirConnectIssue> _issues = [];

    public IReadOnlyList<FhirConnectIssue> Issues => _issues;

    /// <summary>Gets the worst fidelity reported: <see cref="Fidelity.Lossless"/> exactly when there is no issue.</summary>
    public Fidelity Fidelity { get; private set; } = Fidelity.Lossless;

    public bool HasFatal { get; private set; }

    /// <summary>Records an issue. A fatal issue implies <see cref="Fidelity.Unmapped"/>.</summary>
    public void Add(FhirConnectIssueSeverity severity, string code, string message, string? fhirPath, Fidelity fidelity, SourceReadOrigin? origin = null)
    {
        HasFatal |= severity == FhirConnectIssueSeverity.Fatal;
        fidelity = severity == FhirConnectIssueSeverity.Fatal ? Fidelity.Unmapped : fidelity;
        Fidelity = (Fidelity)Math.Max((int)Fidelity, (int)(fidelity == Fidelity.Lossless ? Fidelity.Lossy : fidelity));
        _issues.Add(new FhirConnectIssue(
            severity,
            code,
            message,
            origin?.Location.File ?? string.Empty,
            origin?.Location.Line ?? 0,
            origin?.Location.Column ?? 0,
            string.Empty,
            FhirPath: fhirPath,
            OpenEhrPath: origin?.OpenEhrPath,
            MappingName: origin?.MappingName));
    }
}
