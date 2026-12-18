// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Tests;

public sealed class SqlTemplateLeaseOptionsTests
{
    [Theory]
    [InlineData("LifetimeSeconds", "private-value", "LifetimeSeconds must be an integer")]
    [InlineData("LifetimeSeconds", "3", "LifetimeSeconds must be an integer")]
    [InlineData("LifetimeSeconds", "301", "LifetimeSeconds must be an integer")]
    [InlineData("RenewalIntervalSeconds", "0", "RenewalIntervalSeconds must be an integer")]
    [InlineData("RenewalIntervalSeconds", "10", "RenewalIntervalSeconds must be less than one third of LifetimeSeconds")]
    [InlineData("SafetyMarginSeconds", "0", "SafetyMarginSeconds must be an integer")]
    [InlineData("SafetyMarginSeconds", "25", "SafetyMarginSeconds must allow at least two renewal intervals")]
    public void GivenInvalidLeaseSettings_WhenTheSqlHostBuilds_ThenItRefusesTheSettingWithoutItsValue(
        string option, string value, string error)
    {
        using WebFactory factory = SqlHost().WithSetting($"OpenEhr:Storage:SqlServer:Lease:{option}", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain($"OpenEhr:Storage:SqlServer:Lease:{error}");
        failure.ShouldNotContain("private-value");
    }

    [Fact]
    public void GivenAnUnboundedCommandTimeout_WhenTheSqlHostBuilds_ThenItRefusesTheConnectionSetting()
    {
        using WebFactory factory = SqlHost(commandTimeout: 0);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OpenEhr:Storage:SqlServer:ConnectionString must specify a positive Command Timeout");
        failure.ShouldNotContain("private-password");
    }

    private static WebFactory SqlHost(int commandTimeout = 30) => new WebFactory()
        .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
        .WithSetting(
            "OpenEhr:Storage:SqlServer:ConnectionString",
            $"Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;User ID=openehr;Password=private-password;Connect Timeout=1;Command Timeout={commandTimeout}");
}
