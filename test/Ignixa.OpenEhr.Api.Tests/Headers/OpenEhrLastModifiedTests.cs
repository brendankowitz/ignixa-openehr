// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrLastModifiedTests
{
    [Fact]
    public void GivenATimeWithAnOffset_WhenFormatted_ThenItIsTheRfc1123TimeInGmt()
    {
        var committed = new DateTimeOffset(2009, 7, 23, 8, 15, 56, 765, TimeSpan.FromHours(13));

        OpenEhrLastModified.Format(committed).ShouldBe("Wed, 22 Jul 2009 19:15:56 GMT");
    }
}
