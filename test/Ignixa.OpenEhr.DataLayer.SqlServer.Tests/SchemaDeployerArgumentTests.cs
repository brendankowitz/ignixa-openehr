// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class SchemaDeployerArgumentTests
{
    private const string UnusedConnection = "Server=unused.invalid;Database=unused;Integrated Security=True;Encrypt=False;";

    [Fact]
    public void GivenEmbeddedMigrations_WhenReadingLatestVersion_ThenItIsTheIngestionReceiptQueryMigration()
    {
        SchemaDeployer.LatestVersion.ShouldBe(4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task GivenTargetOutsideTheEmbeddedMigrations_WhenDeploying_ThenItThrowsBeforeConnecting(int targetVersion)
    {
        ArgumentOutOfRangeException ex = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => SchemaDeployer.DeployAsync(UnusedConnection, targetVersion, CancellationToken.None));

        ex.ParamName.ShouldBe("targetVersion");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task GivenBlankConnectionString_WhenDeploying_ThenItThrows(string connectionString)
    {
        ArgumentException ex = await Should.ThrowAsync<ArgumentException>(
            () => SchemaDeployer.DeployAsync(connectionString, CancellationToken.None));

        ex.ParamName.ShouldBe("connectionString");
    }
}
