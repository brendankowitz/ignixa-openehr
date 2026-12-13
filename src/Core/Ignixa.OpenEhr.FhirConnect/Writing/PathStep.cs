// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One parsed step of a FHIR path.</summary>
/// <param name="Kind">The step kind.</param>
/// <param name="Name">The element name (<see cref="PathStepKind.Element"/>) or the requested type name (<see cref="PathStepKind.Type"/>); empty for <see cref="PathStepKind.Where"/>.</param>
/// <param name="WherePath">For <see cref="PathStepKind.Where"/>, the dotted element names compared with the literal; otherwise empty.</param>
/// <param name="Literal">For <see cref="PathStepKind.Where"/>, the unescaped string literal; otherwise null.</param>
internal sealed record PathStep(PathStepKind Kind, string Name, IReadOnlyList<string> WherePath, string? Literal)
{
    public static PathStep Element(string name) => new(PathStepKind.Element, name, [], null);

    public static PathStep Type(string name) => new(PathStepKind.Type, name, [], null);

    public static PathStep Where(IReadOnlyList<string> path, string literal) => new(PathStepKind.Where, string.Empty, path, literal);
}
