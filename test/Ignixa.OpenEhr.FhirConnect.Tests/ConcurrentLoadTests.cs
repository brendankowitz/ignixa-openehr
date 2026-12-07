// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// Loads running on several threads share the parsed schemas. This exercises that path; a race would show as a
/// differing result or an exception, but a pass does not prove its absence.
/// </summary>
public class ConcurrentLoadTests
{
    [Fact]
    public void GivenSeveralLoadsOfTheCorpusAtOnce_WhenLoading_ThenEachEqualsTheSequentialResult()
    {
        var root = RepoRoot.Combine("vendor/fhirconnect-mapping-lib/model");
        var expected = FhirConnectRepository.LoadDirectory(root);

        var results = new FhirConnectLoadResult[8];
        Parallel.For(0, results.Length, i => results[i] = FhirConnectRepository.LoadDirectory(root));

        foreach (var result in results)
        {
            result.Issues.ShouldBe(expected.Issues);
            result.Repository.Models.Keys.ShouldBe(expected.Repository.Models.Keys);
        }
    }
}
