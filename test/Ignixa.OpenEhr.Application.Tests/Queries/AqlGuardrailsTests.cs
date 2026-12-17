// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Queries;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

/// <summary>The AQL guardrail options (<see cref="AqlGuardrailOptions"/>) and the <see cref="AqlGuardrails"/> built from them.</summary>
public sealed class AqlGuardrailsTests
{
    [Fact]
    public void GivenNewOptions_WhenReadingTheGuardrails_ThenAllAreOff()
    {
        var options = new AqlGuardrailOptions();

        options.DefaultFetch.ShouldBeNull();
        options.MaxFetch.ShouldBeNull();
        options.MaxLimit.ShouldBeNull();
        var guardrails = new AqlGuardrails(options);
        guardrails.DefaultFetch.ShouldBeNull();
        guardrails.MaxFetch.ShouldBeNull();
        guardrails.MaxLimit.ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingTheDefaultFetch_ThenItIsRejected(int value)
    {
        var options = new AqlGuardrailOptions { DefaultFetch = 5 };

        Should.Throw<ArgumentOutOfRangeException>(() => options.DefaultFetch = value);
        options.DefaultFetch.ShouldBe(5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingTheMaximumFetch_ThenItIsRejected(int value)
    {
        var options = new AqlGuardrailOptions { MaxFetch = 5 };

        Should.Throw<ArgumentOutOfRangeException>(() => options.MaxFetch = value);
        options.MaxFetch.ShouldBe(5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingTheMaximumLimit_ThenItIsRejected(int value)
    {
        var options = new AqlGuardrailOptions { MaxLimit = 5 };

        Should.Throw<ArgumentOutOfRangeException>(() => options.MaxLimit = value);
        options.MaxLimit.ShouldBe(5);
    }

    [Fact]
    public void GivenAGuardrailSetThenCleared_WhenReading_ThenItIsOffAgain()
    {
        var options = new AqlGuardrailOptions { DefaultFetch = 5, MaxFetch = 6, MaxLimit = 7 };

        options.DefaultFetch = null;
        options.MaxFetch = null;
        options.MaxLimit = null;

        options.DefaultFetch.ShouldBeNull();
        options.MaxFetch.ShouldBeNull();
        options.MaxLimit.ShouldBeNull();
    }

    [Fact]
    public void GivenGuardrailOptions_WhenTheGuardrailsAreBuilt_ThenTheyAreASnapshot()
    {
        var options = new AqlGuardrailOptions { DefaultFetch = 10, MaxFetch = 20, MaxLimit = 30 };
        var guardrails = new AqlGuardrails(options);

        options.MaxFetch = 1;

        guardrails.DefaultFetch.ShouldBe(10);
        guardrails.MaxFetch.ShouldBe(20);
        guardrails.MaxLimit.ShouldBe(30);
    }

    [Fact]
    public void GivenADefaultFetchAboveTheMaximumFetch_WhenTheGuardrailsAreBuilt_ThenItIsAConfigurationError()
    {
        var options = new AqlGuardrailOptions { DefaultFetch = 101, MaxFetch = 100 };

        InvalidOperationException invalid = Should.Throw<InvalidOperationException>(() => new AqlGuardrails(options));

        invalid.Message.ShouldContain(nameof(AqlGuardrailOptions.DefaultFetch));
        invalid.Message.ShouldContain(nameof(AqlGuardrailOptions.MaxFetch));
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(1, 100)]
    [InlineData(100, null)]
    [InlineData(null, 100)]
    public void GivenADefaultFetchWithinTheMaximumFetch_WhenTheGuardrailsAreBuilt_ThenTheyAreAccepted(int? defaultFetch, int? maxFetch)
    {
        var options = new AqlGuardrailOptions { DefaultFetch = defaultFetch, MaxFetch = maxFetch };

        Should.NotThrow(() => new AqlGuardrails(options));
    }
}
