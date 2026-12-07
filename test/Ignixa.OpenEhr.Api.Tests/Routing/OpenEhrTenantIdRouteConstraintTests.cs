// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Routing;
using Microsoft.AspNetCore.Routing;

namespace Ignixa.OpenEhr.Api.Tests.Routing;

public sealed class OpenEhrTenantIdRouteConstraintTests
{
    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("10")]
    [InlineData("2147483647")]
    public void GivenPositiveCanonicalInteger_WhenMatched_ThenAccepted(string value)
    {
        Match(value).ShouldBeTrue();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("00")]
    [InlineData("01")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("abc")]
    [InlineData("1a")]
    [InlineData("1.0")]
    [InlineData("1 ")]
    [InlineData(" 1")]
    [InlineData("")]
    [InlineData("1\0")]
    [InlineData("12\0\0")]
    [InlineData("2147483648")]
    [InlineData("99999999999999999999")]
    [InlineData("١")] // Arabic-Indic digit one: a Unicode digit, not an ASCII digit.
    [InlineData("１")] // Full-width digit one: a Unicode digit, not an ASCII digit.
    [InlineData("１２")]
    [InlineData("1２")]
    public void GivenNonCanonicalOrOutOfRangeValue_WhenMatched_ThenRejected(string value)
    {
        Match(value).ShouldBeFalse();
    }

    [Fact]
    public void GivenMissingRouteValue_WhenMatched_ThenRejected()
    {
        var constraint = new OpenEhrTenantIdRouteConstraint();

        bool result = constraint.Match(null, null, "tenantId", [], RouteDirection.IncomingRequest);

        result.ShouldBeFalse();
    }

    [Fact]
    public void GivenIntegerRouteValue_WhenMatched_ThenAcceptedForLinkGeneration()
    {
        var constraint = new OpenEhrTenantIdRouteConstraint();
        var values = new RouteValueDictionary { ["tenantId"] = 3 };

        bool result = constraint.Match(null, null, "tenantId", values, RouteDirection.UrlGeneration);

        result.ShouldBeTrue();
    }

    private static bool Match(string value)
    {
        var constraint = new OpenEhrTenantIdRouteConstraint();
        var values = new RouteValueDictionary { ["tenantId"] = value };

        return constraint.Match(null, null, "tenantId", values, RouteDirection.IncomingRequest);
    }
}
