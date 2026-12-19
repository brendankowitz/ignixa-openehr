// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Xunit.Abstractions;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Trait("Category", "BenchmarkSeed")]
public sealed class AqlBenchmarkSeedTests(SqlServerTestDatabases databases, ITestOutputHelper output) : IClassFixture<SqlServerTestDatabases>
{
    [SqlServerBenchmarkFact]
    public async Task GivenVerifiedV4_WhenRestoring_ThenOnlyPinnedBackupLoadsIntoFreshDatabase()
    {
        string directory = Environment.GetEnvironmentVariable(AqlBenchmarkSeed.DirectoryVariable).ShouldNotBeNull();
        var seed = new AqlBenchmarkSeed(directory, null);
        AqlBenchmarkDataset first = await AqlBenchmarkDataset.CreateAsync(databases, output.WriteLine, CancellationToken.None, 3, seed);
        string path = Path.Combine(directory, "v4.bak");
        File.Exists(path).ShouldBeTrue();
        await using FileStream file = File.OpenRead(path);
        string hash = Convert.ToHexString(await SHA256.HashDataAsync(file));
        await Should.ThrowAsync<InvalidDataException>(() => AqlBenchmarkDataset.CreateAsync(
            databases, output.WriteLine, CancellationToken.None, 3, new AqlBenchmarkSeed(directory, new string('0', 64))));
        AqlBenchmarkDataset restored = await AqlBenchmarkDataset.CreateAsync(
            databases, output.WriteLine, CancellationToken.None, 3, new AqlBenchmarkSeed(directory, hash));
        new SqlConnectionStringBuilder(restored.Database).InitialCatalog.ShouldNotBe(new SqlConnectionStringBuilder(first.Database).InitialCatalog);
        (await restored.CountAsync(CancellationToken.None)).ShouldBe(new AqlBenchmarkDataset.Counts(3, 30, 3, 330));
        (await TestSql.ScalarAsync<int>(restored.Database, "SELECT COUNT(*) FROM dbo.NumericFact;")).ShouldBe(120);
    }
}
