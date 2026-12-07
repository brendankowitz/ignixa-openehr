// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes.Tests.RiFixtures;

/// <summary>
/// A case where the IG at f2e891a decides a fixture direction differently from what the RI at 048cb61 produces.
/// The golden runner asserts this instead of the RI's fidelity (and, when <see cref="ExpectedJson"/> is set,
/// instead of the partner file), so the vendored bytes stay unchanged and the divergence is stated in one place.
/// </summary>
/// <param name="IgReference">The IG page and rule that decides it, e.g. <c>mapping-dv-text-to-string.md, row dv-text.language</c>.</param>
/// <param name="Reason">What the IG says and how it differs from the RI fixture.</param>
/// <param name="Fidelity">The IG-defined fidelity.</param>
/// <param name="ExpectedJson">
/// The IG-defined produced value, compared whole in place of the partner file (subject to the case's declared <see cref="RiCatalog.ExpectedDifferences"/>, if any); <see langword="null"/>
/// when the IG changes only the fidelity (the partner file still applies) or the result is unmapped.
/// </param>
/// <param name="IssuePaths">Issue paths the result must report, each at least once.</param>
internal sealed record IgSupersession(
    string IgReference,
    string Reason,
    Fidelity Fidelity,
    string? ExpectedJson,
    IReadOnlyList<string> IssuePaths);
