// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Loads what <c>seed.json</c> loaded into EHRbase into a SQL Server store through the real commit path. Everything
/// EHRbase generated (EHR ids, object uids, contribution ids, commit times) is chosen here deterministically from the
/// seed key, and the system id is EHRbase's (<c>ehrdb</c>), so the capture's placeholders expand to exact values and no
/// identifier or system id needs a lossy comparison. Only what the oracle stored is loaded: an EHR or version whose
/// seed status is not a success (<c>EHR01/all_types</c>, <c>EHR02/all_types_v2</c>, HTTP 422) is not committed, because
/// the oracle's answers were computed without it.
/// </summary>
internal static class OracleSeeder
{
    /// <summary>The system id EHRbase 2.39.0 reports as <c>{{SYSTEM_ID}}</c>.</summary>
    public const string SystemId = "ehrdb";

    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";

    /// <summary>Commits the seed into <paramref name="store"/> for <paramref name="tenant"/>.</summary>
    public static async Task<OracleIdentities> SeedAsync(
        SqlServerOpenEhrStore store, TenantId tenant, OracleSeedFile seed, CancellationToken cancellationToken)
    {
        var identities = new OracleIdentities();
        var ehrIds = new Dictionary<string, Guid>(StringComparer.Ordinal);

        // Every EHR is created at minute 0 (a commit may not precede its EHR's creation); each later commit gets the next
        // minute, so times are distinct, increasing and independent of the clock.
        DateTimeOffset created = TestRm.At(0);
        foreach (OracleSeedFile.Ehr ehr in seed.Ehrs.Where(e => e.Status == OracleSeedFile.Created))
        {
            Guid ehrId = IdFor(ehr.Key);
            Guid statusUid = IdFor(ehr.Key + "/ehr_status");
            ehrIds[ehr.Key] = ehrId;
            identities.Register("EHR:" + ehr.Key, ehrId.ToString("D"));
            identities.Register("EHR_STATUS:" + ehr.Key, statusUid.ToString("D"));
            identities.Register($"TIME:{ehr.Key}:ehr_created", created.ToString(TimeFormat, CultureInfo.InvariantCulture));

            EhrStatus status = OpenEhrJson.Deserialize<EhrStatus>(OracleCorpus.ReadVendorFile(ehr.Source));
            ObjectVersionId uid = TestRm.VersionId(statusUid, 1, SystemId);
            status.Uid = uid;
            var version = new VersionWrite(
                VersionedObjectKind.EhrStatus, statusUid, VersionOperation.Create, uid, null, AuditAt(created, 1), OpenEhrTerms.Complete, created, status);
            Guid statusContributionUid = IdFor(ehr.Key + "/ehr_status:contribution");
            identities.Register($"CONTRIBUTION:{ehr.Key}:ehr_status:v1", statusContributionUid.ToString("D"));
            await CommitAsync(store, tenant, ehrId, statusContributionUid, created, version, new NewEhrWrite(ehrId, SystemId, created), cancellationToken);
        }

        int minute = 0;
        foreach (OracleSeedFile.Composition composition in seed.Compositions)
        {
            Guid compositionUid = IdFor(composition.Key);
            bool registered = false;
            int expectedNumber = 1;
            foreach (OracleSeedFile.Version stored in composition.Versions.Where(v => v.Status == OracleSeedFile.Stored))
            {
                if (stored.Number != expectedNumber++)
                {
                    throw new InvalidOperationException($"{composition.Key}: the stored versions are not numbered 1, 2, ... in order.");
                }

                if (!registered)
                {
                    identities.Register("COMPOSITION:" + composition.Key, compositionUid.ToString("D"));
                    registered = true;
                }

                DateTimeOffset time = TestRm.At(++minute);
                Guid contributionUid = IdFor($"{composition.Key}:v{stored.Number}:contribution");
                identities.Register($"CONTRIBUTION:{composition.Key}:v{stored.Number}", contributionUid.ToString("D"));
                identities.Register($"TIME:{composition.Key}:v{stored.Number}:committed", time.ToString(TimeFormat, CultureInfo.InvariantCulture));

                Composition content = OpenEhrJson.Deserialize<Composition>(OracleCorpus.ReadVendorFile(stored.Source));
                ObjectVersionId uid = TestRm.VersionId(compositionUid, stored.Number, SystemId);
                content.Uid = uid;
                var version = new VersionWrite(
                    VersionedObjectKind.Composition,
                    compositionUid,
                    stored.Number == 1 ? VersionOperation.Create : VersionOperation.Update,
                    uid,
                    stored.Number == 1 ? null : TestRm.VersionId(compositionUid, stored.Number - 1, SystemId),
                    AuditAt(time, stored.Number),
                    OpenEhrTerms.Complete,
                    time,
                    content);
                await CommitAsync(store, tenant, ehrIds[composition.EhrKey], contributionUid, time, version, null, cancellationToken);
            }
        }

        return identities;
    }

    private static async Task CommitAsync(
        SqlServerOpenEhrStore store,
        TenantId tenant,
        Guid ehrId,
        Guid contributionUid,
        DateTimeOffset time,
        VersionWrite version,
        NewEhrWrite? newEhr,
        CancellationToken cancellationToken)
    {
        var contribution = new ContributionWrite(contributionUid, ehrId, version.CommitAudit, time, [version], newEhr);
        await store.CommitAsync(tenant, contribution, null, cancellationToken);
    }

    /// <summary>A commit audit in EHRbase's system: creation for the first version, modification after.</summary>
    private static AuditDetails AuditAt(DateTimeOffset time, int number)
    {
        AuditDetails audit = number == 1
            ? TestRm.Audit(time)
            : TestRm.Audit(time, OpenEhrTerms.Modification, OpenEhrTerms.ModificationRubric);
        audit.SystemId = SystemId;
        return audit;
    }

    /// <summary>A stable GUID for <paramref name="key"/>, so a failure names the same ids on every run.</summary>
    private static Guid IdFor(string key) => new(SHA256.HashData(Encoding.UTF8.GetBytes("ignixa-ehrbase-oracle:" + key)).AsSpan(0, 16));
}
