// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>An accepted file and the YAML positions of its nodes, so issues found after reading can still point into it.</summary>
/// <param name="Path">The source path as supplied.</param>
/// <param name="Positions">The positions of every node by JSON Pointer.</param>
internal sealed record SourceFile(string Path, SourcePositions Positions)
{
    /// <summary>Creates a fatal issue positioned at <paramref name="pointer"/> (or its nearest existing ancestor).</summary>
    public FhirConnectIssue Fatal(string code, string pointer, string message)
    {
        var position = Positions.Locate(pointer);
        return new FhirConnectIssue(FhirConnectIssueSeverity.Fatal, code, message, Path, position.Line, position.Column, pointer)
        {
            Category = FhirConnectIssueCategory.Configuration,
        };
    }
}
