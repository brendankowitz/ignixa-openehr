// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Queries;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

/// <summary>The AQL guardrail options of <see cref="OpenEhrApplicationOptions"/> and the <see cref="AqlGuardrails"/> built from them.</summary>
public sealed class AqlGuardrailsTests
{
    [Fact]
    public void GivenNewOptions_WhenReadingTheGuardrails_ThenAllAreOff()
    {
        var options = new OpenEhrApplicationOptions();

        options.AqlDefaultFetch.ShouldBeNull();
        options.AqlMaxFetch.ShouldBeNull();
        options.AqlMaxLimit.ShouldBeNull();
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
        var options = new OpenEhrApplicationOptions { AqlDefaultFetch = 5 };

        Should.Throw<ArgumentOutOfRangeException>(() => options.AqlDefaultFetch = value);
        options.AqlDefaultFetch.ShouldBe(5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingTheMaximumFetch_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions { AqlMaxFetch = 5 };

        Should.Throw<ArgumentOutOfRangeException>(() => options.AqlMaxFetch = value);
        options.AqlMaxFetch.ShouldBe(5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenANonPositiveValue_WhenSettingTheMaximumLimit_ThenItIsRejected(int value)
    {
        var options = new OpenEhrApplicationOptions { AqlMaxLimit = 5 };

        Should.Throw<ArgumentOutOfRangeException>(() => options.AqlMaxLimit = value);
        options.AqlMaxLimit.ShouldBe(5);
    }

    [Fact]
    public void GivenAGuardrailSetThenCleared_WhenReading_ThenItIsOffAgain()
    {
        var options = new OpenEhrApplicationOptions { AqlDefaultFetch = 5, AqlMaxFetch = 6, AqlMaxLimit = 7 };

        options.AqlDefaultFetch = null;
        options.AqlMaxFetch = null;
        options.AqlMaxLimit = null;

        options.AqlDefaultFetch.ShouldBeNull();
        options.AqlMaxFetch.ShouldBeNull();
        options.AqlMaxLimit.ShouldBeNull();
    }

    [Fact]
    public void GivenGuardrailOptions_WhenTheGuardrailsAreBuilt_ThenTheyAreASnapshot()
    {
        var options = new OpenEhrApplicationOptions { AqlDefaultFetch = 10, AqlMaxFetch = 20, AqlMaxLimit = 30 };
        var guardrails = new AqlGuardrails(options);

        options.AqlMaxFetch = 1;

        guardrails.DefaultFetch.ShouldBe(10);
        guardrails.MaxFetch.ShouldBe(20);
        guardrails.MaxLimit.ShouldBe(30);
    }

    [Fact]
    public void GivenADefaultFetchAboveTheMaximumFetch_WhenTheGuardrailsAreBuilt_ThenItIsAConfigurationError()
    {
        var options = new OpenEhrApplicationOptions { AqlDefaultFetch = 101, AqlMaxFetch = 100 };

        InvalidOperationException invalid = Should.Throw<InvalidOperationException>(() => new AqlGuardrails(options));

        invalid.Message.ShouldContain(nameof(OpenEhrApplicationOptions.AqlDefaultFetch));
        invalid.Message.ShouldContain(nameof(OpenEhrApplicationOptions.AqlMaxFetch));
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(1, 100)]
    [InlineData(100, null)]
    [InlineData(null, 100)]
    public void GivenADefaultFetchWithinTheMaximumFetch_WhenTheGuardrailsAreBuilt_ThenTheyAreAccepted(int? defaultFetch, int? maxFetch)
    {
        var options = new OpenEhrApplicationOptions { AqlDefaultFetch = defaultFetch, AqlMaxFetch = maxFetch };

        Should.NotThrow(() => new AqlGuardrails(options));
    }
}
