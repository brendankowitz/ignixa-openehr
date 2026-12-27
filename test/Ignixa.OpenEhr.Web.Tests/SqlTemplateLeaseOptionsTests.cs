// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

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
    [InlineData("SafetyMarginSeconds", "20", "SafetyMarginSeconds must allow at least two renewal intervals")]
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

    [Theory]
    [InlineData(null, null, null, 30, 5, 5)]
    [InlineData("4", "1", "1", 4, 1, 1)]
    public void GivenValidLeaseIntervals_WhenBindingOptions_ThenTheStoreRetainsItsDefaultCommandTimeout(
        string? lifetime, string? renewal, string? margin, int expectedLifetime, int expectedRenewal, int expectedMargin)
    {
        const string prefix = "OpenEhr:Storage:SqlServer";
        var values = new Dictionary<string, string?>
        {
            ["OpenEhr:Storage:Provider"] = "SqlServer",
            [$"{prefix}:ConnectionString"] = "Server=unused;Database=openehr;Integrated Security=true",
        };
        if (lifetime is not null)
        {
            values[$"{prefix}:Lease:LifetimeSeconds"] = lifetime;
            values[$"{prefix}:Lease:RenewalIntervalSeconds"] = renewal;
            values[$"{prefix}:Lease:SafetyMarginSeconds"] = margin;
        }

        using var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(values);
        var options = new OpenEhrStorageOptions();
        new OpenEhrStorageOptionsSetup(configuration).Configure(options);

        OpenEhrSqlServerStorageOptions sql = options.SqlServer.ShouldNotBeNull();
        sql.Lease.LifetimeSeconds.ShouldBe(expectedLifetime);
        sql.Lease.RenewalIntervalSeconds.ShouldBe(expectedRenewal);
        sql.Lease.SafetyMarginSeconds.ShouldBe(expectedMargin);
        new SqlConnectionStringBuilder(sql.ConnectionString).CommandTimeout.ShouldBe(30);
    }

    private static WebFactory SqlHost(int commandTimeout = 30) => new WebFactory()
        .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
        .WithSetting(
            "OpenEhr:Storage:SqlServer:ConnectionString",
            $"Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;User ID=openehr;Password=private-password;Connect Timeout=1;Command Timeout={commandTimeout}");
}
