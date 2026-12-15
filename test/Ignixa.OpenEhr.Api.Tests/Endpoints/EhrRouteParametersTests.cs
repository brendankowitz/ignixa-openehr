// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Endpoints;
using Ignixa.OpenEhr.Application;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

public sealed class EhrRouteParametersTests
{
    [Theory]
    [InlineData("0826851c-c4c2-4d61-92b9-410fb8275ff0")]
    [InlineData("0826851C-C4C2-4D61-92B9-410FB8275FF0")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void GivenAUuidInItsCanonicalForm_WhenParsed_ThenAccepted(string value)
    {
        EhrRouteParameters.TryParseUuid(value, out Guid uuid).ShouldBeTrue();
        uuid.ShouldBe(Guid.ParseExact(value, "D"));
    }

    // Every value is 36 characters, the length of the canonical form, so only its layout and digits can refuse it.
    [Theory]
    [InlineData("0xABCDEF-1234-4234-9234-123456789012")]
    [InlineData("0XABCDEF-1234-4234-9234-123456789012")]
    [InlineData("+1234567-1234-4234-9234-123456789012")]
    [InlineData("01234567-+123-4234-9234-123456789012")]
    [InlineData("01234567-1234-4234-9234-+23456789012")]
    [InlineData("01234567-0x12-4234-9234-123456789012")]
    [InlineData("01234567-1234-0X34-9234-123456789012")]
    [InlineData("-1234567-1234-4234-9234-123456789012")]
    [InlineData("01234567-1234-4234-9234-12345678901g")]
    [InlineData("０1234567-1234-4234-9234-123456789012")] // Full-width digit zero: a Unicode digit, not an ASCII one.
    [InlineData("012345678-234-4234-9234-123456789012")]
    [InlineData("01234567-1234-4234-9234_123456789012")]
    [InlineData(" 1234567-1234-4234-9234-123456789012")]
    [InlineData("01234567-1234-4234-9234-12345678901 ")]
    [InlineData("{1234567-1234-4234-9234-12345678901}")]
    [InlineData("0123456712344234923412345678901234ab")]
    public void GivenAThirtySixCharacterValueThatIsNotTheCanonicalLayout_WhenParsed_ThenRefused(string value)
    {
        value.Length.ShouldBe(36);

        EhrRouteParameters.TryParseUuid(value, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0826851cc4c24d6192b9410fb8275ff0")]
    [InlineData("{0826851c-c4c2-4d61-92b9-410fb8275ff0}")]
    [InlineData(" 0826851c-c4c2-4d61-92b9-410fb8275ff0")]
    public void GivenAnotherLength_WhenParsed_ThenRefused(string? value)
    {
        EhrRouteParameters.TryParseUuid(value, out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenAValueThatIsNotTheCanonicalLayout_WhenReadAsARouteUuid_ThenInvalidNamingTheParameterButNotTheValue()
    {
        OpenEhrResult<Guid> result = EhrRouteParameters.Uuid("0xABCDEF-1234-4234-9234-123456789012", EhrRouteParameters.EhrId);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["ehr_id is not a UUID."]);
    }
}
