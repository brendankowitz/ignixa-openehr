// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class FhirConnectLoadOptionsTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenNonPositiveLimit_WhenCreatingOptions_ThenThrows(int value)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new FhirConnectLoadOptions { MaxFileBytes = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new FhirConnectLoadOptions { MaxDepth = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new FhirConnectLoadOptions { MaxNodes = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new FhirConnectLoadOptions { MaxFiles = value });
    }

    [Fact]
    public void GivenDefaultOptions_WhenReadingMaxFiles_ThenTenThousand()
    {
        new FhirConnectLoadOptions().MaxFiles.ShouldBe(10_000);
    }

    [Fact]
    public void GivenMaxDepthAboveTheRecursionCap_WhenCreatingOptions_ThenThrows()
    {
        // Validation and typing recurse over nesting; an unbounded depth could overflow the stack.
        new FhirConnectLoadOptions { MaxDepth = 1_000 }.MaxDepth.ShouldBe(1_000);
        Should.Throw<ArgumentOutOfRangeException>(() => new FhirConnectLoadOptions { MaxDepth = 1_001 });
    }
}
