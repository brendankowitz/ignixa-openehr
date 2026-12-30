// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Undoes the newest migrations in place. The store writes only the latest schema, so a test that needs an older database
/// with rows a store wrote seeds the latest one and reverts it.
/// </summary>
internal static class SchemaReverts
{
    /// <summary>Undoes migration 9 of a database at the latest version.</summary>
    public static async Task ToVersionEightAsync(string database)
    {
        await TestSql.ExecuteAsync(
            database,
            """
            DROP TRIGGER dbo.TR_ObjectVersion_IsQueryable;
            DROP INDEX IX_ObjectVersion_NumericFactsUntrusted ON dbo.ObjectVersion;
            ALTER TABLE dbo.ObjectVersion DROP CONSTRAINT DF_ObjectVersion_NumericFactsTrusted;
            ALTER TABLE dbo.ObjectVersion DROP COLUMN NumericFactsTrusted;
            ALTER TABLE dbo.Ehr DROP CONSTRAINT DF_Ehr_IsQueryable;
            ALTER TABLE dbo.Ehr DROP COLUMN IsQueryable;
            DELETE FROM dbo.SchemaVersion WHERE Version = 9;
            """);
        await ShouldBeAtAsync(database, 8);
    }

    /// <summary>Undoes migrations 9 and 8 of a database at the latest version.</summary>
    public static async Task ToVersionSevenAsync(string database)
    {
        await ToVersionEightAsync(database);
        await TestSql.ExecuteAsync(
            database,
            """
            DROP TABLE dbo.PurgeDigest;
            DROP TABLE dbo.PurgedObject;
            DROP TABLE dbo.PurgeTombstone;
            DROP TABLE dbo.ContributionSource;
            DROP INDEX IX_IngestionReceipt_Contribution ON dbo.IngestionReceipt;
            DROP INDEX IX_IngestionAssociation_VersionedObject ON dbo.IngestionAssociation;
            DELETE FROM dbo.SchemaVersion WHERE Version = 8;
            """);
        await ShouldBeAtAsync(database, 7);
    }

    /// <summary>Undoes migrations 9 to 7 of a database at the latest version, which must hold no directory.</summary>
    public static async Task ToVersionSixAsync(string database)
    {
        await ToVersionSevenAsync(database);
        await TestSql.ExecuteAsync(
            database,
            """
            DROP INDEX UX_VersionedObject_Directory ON dbo.VersionedObject;
            ALTER TABLE dbo.VersionedObject DROP CONSTRAINT CK_VersionedObject_Kind;
            ALTER TABLE dbo.VersionedObject ADD CONSTRAINT CK_VersionedObject_Kind CHECK (Kind IN (1, 2));
            DELETE FROM dbo.SchemaVersion WHERE Version = 7;
            """);
        await ShouldBeAtAsync(database, 6);
    }

    /// <summary>Undoes migrations 9 to 5 of a database at the latest version, which must hold no directory.</summary>
    public static async Task ToVersionFourAsync(string database)
    {
        await ToVersionSixAsync(database);
        await TestSql.ExecuteAsync(
            database,
            """
            DROP TABLE dbo.TemplateAuthorityLease;
            DROP TABLE dbo.TemplateProtection;
            DROP TABLE dbo.CompositionTemplateReference;
            ALTER TABLE dbo.Template DROP COLUMN Revision;
            DROP TABLE dbo.ItemTag;
            DROP TABLE dbo.StoredQuery;
            DROP TABLE dbo.NumericFact;
            DROP TABLE dbo.NumericPath;
            DROP INDEX IX_ObjectVersion_NumericFactsIncomplete ON dbo.ObjectVersion;
            DROP INDEX IX_ObjectVersion_LatestLive ON dbo.ObjectVersion;
            ALTER TABLE dbo.ObjectVersion DROP CONSTRAINT DF_ObjectVersion_NumericFactsComplete;
            ALTER TABLE dbo.ObjectVersion DROP COLUMN NumericFactsComplete;
            DELETE FROM dbo.SchemaVersion WHERE Version IN (5, 6);
            """);
        await ShouldBeAtAsync(database, 4);
    }

    private static async Task ShouldBeAtAsync(string database, int version) =>
        (await TestSql.ScalarAsync<int>(database, "SELECT MAX(Version) FROM dbo.SchemaVersion;")).ShouldBe(version);
}
