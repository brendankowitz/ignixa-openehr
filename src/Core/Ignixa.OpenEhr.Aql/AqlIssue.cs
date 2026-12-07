// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql;

/// <summary>A problem found in a query. <paramref name="Construct"/> is set for <see cref="AqlIssueKind.Unsupported"/> issues.</summary>
public sealed record AqlIssue(AqlIssueKind Kind, string Message, AqlPosition Position, string? Construct = null)
{
    public override string ToString() => $"{Position}: {Message}";
}
