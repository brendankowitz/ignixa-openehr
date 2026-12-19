// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application.Sdt;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrSdtWarningsTests
{
    [Fact]
    public void GivenAggregatedWarnings_WhenWritingTheHeader_ThenOnlyKnownCodesAreEmittedInOrder()
    {
        HttpResponse response = new DefaultHttpContext().Response;

        OpenEhrSdtWarnings.Set(
            response,
            [new("other", 2), new("defaulted-time", 751), new("private-marker", 5), new("assumed-reference", 1)],
            SdtWarningCount.Codes);

        response.Headers["OpenEhr-Sdt-Warnings"].ShouldHaveSingleItem()
            .ShouldBe("assumed-reference=1, defaulted-time=751, other=2");
    }

    [Fact]
    public void GivenNoWarnings_WhenWritingTheHeader_ThenItIsOmitted()
    {
        HttpResponse response = new DefaultHttpContext().Response;

        OpenEhrSdtWarnings.Set(response, [], SdtWarningCount.Codes);

        response.Headers.ContainsKey("OpenEhr-Sdt-Warnings").ShouldBeFalse();
    }
}
