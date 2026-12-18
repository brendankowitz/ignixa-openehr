// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.EhrDirectory;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>The bounds of <see cref="DirectoryGuardrailOptions"/>: their defaults, and positive values only.</summary>
public sealed class DirectoryGuardrailOptionsTests
{
    [Fact]
    public void GivenNewOptions_WhenRead_ThenTheBoundsHaveTheirDefaults()
    {
        var options = new DirectoryGuardrailOptions();

        options.MaxDepth.ShouldBe(32);
        options.MaxItemsPerFolder.ShouldBe(1000);
        options.MaxFolders.ShouldBe(1000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenAZeroOrNegativeValue_WhenABoundIsSet_ThenItIsRejectedAndTheBoundKept(int value)
    {
        var options = new DirectoryGuardrailOptions();

        Should.Throw<ArgumentOutOfRangeException>(() => options.MaxDepth = value);
        Should.Throw<ArgumentOutOfRangeException>(() => options.MaxItemsPerFolder = value);
        Should.Throw<ArgumentOutOfRangeException>(() => options.MaxFolders = value);
        options.MaxDepth.ShouldBe(32);
        options.MaxItemsPerFolder.ShouldBe(1000);
        options.MaxFolders.ShouldBe(1000);
    }

    [Fact]
    public void GivenPositiveValues_WhenTheBoundsAreSet_ThenTheyAreKept()
    {
        var options = new DirectoryGuardrailOptions { MaxDepth = 1, MaxItemsPerFolder = 2, MaxFolders = 3 };

        options.MaxDepth.ShouldBe(1);
        options.MaxItemsPerFolder.ShouldBe(2);
        options.MaxFolders.ShouldBe(3);
    }
}
