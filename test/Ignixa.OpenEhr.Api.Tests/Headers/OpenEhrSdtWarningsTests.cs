// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrSdtWarningsTests
{
    [Fact]
    public void GivenAggregatedWarnings_WhenWritingTheHeader_ThenKnownCodesAreSummedAndUnknownCodesFoldIntoOther()
    {
        HttpResponse response = new DefaultHttpContext().Response;

        OpenEhrSdtWarnings.Set(
            response,
            [new("other", 2), new("defaulted-time", 751), new("private-marker", 5), new("assumed-reference", 1),
                new("missing-term", 6), new("assumed-reference", 3)]);

        response.Headers["OpenEhr-Sdt-Warnings"].ShouldHaveSingleItem()
            .ShouldBe("assumed-reference=4, defaulted-time=751, missing-term=6, other=7");
    }

    [Fact]
    public void GivenNoWarnings_WhenWritingTheHeader_ThenItIsOmitted()
    {
        HttpResponse response = new DefaultHttpContext().Response;

        OpenEhrSdtWarnings.Set(response, []);

        response.Headers.ContainsKey("OpenEhr-Sdt-Warnings").ShouldBeFalse();
    }
}
