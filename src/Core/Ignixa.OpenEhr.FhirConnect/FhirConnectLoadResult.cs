// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>The outcome of <see cref="FhirConnectRepository.Load"/>: the usable mappings and every issue found.</summary>
/// <param name="Repository">The accepted documents and fully resolved contexts; rejected files and contexts are absent.</param>
/// <param name="Issues">Every issue: per file in load order, then duplicate names, then per context in name order.</param>
public sealed record FhirConnectLoadResult(FhirConnectRepository Repository, IReadOnlyList<FhirConnectIssue> Issues)
{
    /// <summary>Gets a value indicating whether any file or context was rejected.</summary>
    public bool HasFatal => Issues.Any(issue => issue.Severity == FhirConnectIssueSeverity.Fatal);
}
