// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore
{
    private const string SelectVersionedObjectSql =
        """
        SELECT Kind, TimeCreated
        FROM dbo.VersionedObject
        WHERE TenantId = @tenantId AND EhrId = @ehrId AND ObjectUid = @objectUid;
        """;

    // The object whose kind is VersionedObjectKind.Folder. The literal is what lets the filtered directory index answer.
    private const string SelectDirectoryUidSql =
        """
        SELECT ObjectUid
        FROM dbo.VersionedObject
        WHERE TenantId = @tenantId AND EhrId = @ehrId AND Kind = 3;
        """;

    // The versions of one object; the statements below append their filter and order. Column order is ReadVersion's.
    private const string SelectObjectVersionsSql =
        """
        SELECT v.VersionUid, v.ObjectUid, o.Kind, v.TrunkVersion, v.PrecedingVersionUid, v.ContributionUid,
               v.AuditJson, v.LifecycleState, v.TimeCommitted, v.DataJson
        FROM dbo.ObjectVersion AS v
        JOIN dbo.VersionedObject AS o
            ON o.TenantId = v.TenantId AND o.EhrId = v.EhrId AND o.ObjectUid = v.ObjectUid
        WHERE v.TenantId = @tenantId AND v.EhrId = @ehrId AND v.ObjectUid = @objectUid
        """;

    private const string SelectVersionsSql = SelectObjectVersionsSql +
        """

        ORDER BY v.TrunkVersion;
        """;

    private const string SelectLatestVersionSql = SelectObjectVersionsSql +
        """

            AND v.IsLatest = 1;
        """;

    private const string SelectVersionByUidSql = SelectObjectVersionsSql +
        """

            AND v.VersionUid = @versionUid AND DATALENGTH(v.VersionUid) = DATALENGTH(@versionUid);
        """;

    private const string SelectVersionAtTimeSql = SelectObjectVersionsSql +
        """

            AND v.TimeCommitted <= @time
        ORDER BY v.TimeCommitted DESC, v.TrunkVersion DESC
        OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY;
        """;

    /// <inheritdoc />
    public Task<VersionedObjectRecord?> GetVersionedObjectAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        QueryFirstOrDefaultAsync(
            tenantId,
            SelectVersionedObjectSql,
            reader => new VersionedObjectRecord(uid, ehrId, (VersionedObjectKind)reader.GetByte(0), reader.GetUtcDateTimeOffset(1)),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId),
            SqlParameters.UniqueIdentifier("@objectUid", uid));

    /// <inheritdoc />
    public Task<VersionRecord?> GetLatestVersionAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        QueryFirstOrDefaultAsync(
            tenantId,
            SelectLatestVersionSql,
            reader => ReadVersion(reader, ehrId),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId),
            SqlParameters.UniqueIdentifier("@objectUid", uid));

    /// <inheritdoc />
    public async Task<VersionRecord?> GetVersionAsync(
        TenantId tenantId, Guid ehrId, ObjectVersionId versionUid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(versionUid);
        TenantId.ThrowIfDefault(tenantId);

        // The caller's object is mutable: its value is read once, and only the parsed copy is used after that. A
        // malformed selector is the caller's error, refused before any database access.
        if (!ObjectVersionId.TryParse(versionUid.Value, out ObjectVersionId? selector))
        {
            throw new ArgumentException("The version uid is not a valid OBJECT_VERSION_ID.", nameof(versionUid));
        }

        // Observed before the object id is judged: every other path sees the token when it opens its connection, and the
        // answer below needs none. A malformed selector, above, keeps precedence over a canceled token.
        cancellationToken.ThrowIfCancellationRequested();

        // Every stored uid's object id is a lower-case D-form UUID (VersionWrite enforces it), so a selector spelled any
        // other way (not a UUID, the N form, upper case) names no stored object. The whole uid must still match exactly,
        // so a branch version matches nothing, since only trunk versions are stored.
        string objectId = selector.ObjectIdPart;
        if (!Guid.TryParseExact(objectId, "D", out Guid uid)
            || !string.Equals(objectId, uid.ToString("D"), StringComparison.Ordinal))
        {
            return null;
        }

        return await QueryFirstOrDefaultAsync(
            tenantId,
            SelectVersionByUidSql,
            reader => ReadVersion(reader, ehrId),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId),
            SqlParameters.UniqueIdentifier("@objectUid", uid),
            SqlParameters.NVarCharMax("@versionUid", selector.Value));
    }

    /// <inheritdoc />
    public Task<VersionRecord?> GetVersionAtTimeAsync(
        TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken) =>
        QueryFirstOrDefaultAsync(
            tenantId,
            SelectVersionAtTimeSql,
            reader => ReadVersion(reader, ehrId),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId),
            SqlParameters.UniqueIdentifier("@objectUid", uid),
            SqlParameters.DateTime2Utc("@time", time));

    /// <inheritdoc />
    public async Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken) =>
        await QueryListAsync(
            tenantId,
            SelectVersionsSql,
            reader => ReadVersion(reader, ehrId),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId),
            SqlParameters.UniqueIdentifier("@objectUid", uid));

    /// <inheritdoc />
    public Task<Guid?> GetDirectoryUidAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        QueryFirstOrDefaultAsync<Guid?>(
            tenantId,
            SelectDirectoryUidSql,
            static reader => reader.GetGuid(0),
            cancellationToken,
            SqlParameters.UniqueIdentifier("@ehrId", ehrId));

    /// <summary>Maps a row of <see cref="SelectObjectVersionsSql"/> to a record of fresh RM objects.</summary>
    /// <exception cref="OpenEhrJsonException">The stored audit or data is not valid canonical JSON.</exception>
    private static VersionRecord ReadVersion(SqlDataReader reader, Guid ehrId)
    {
        var kind = (VersionedObjectKind)reader.GetByte(2);
        string? precedingUid = reader.GetNullableString(4);
        string? dataJson = reader.GetNullableString(9);
        return new VersionRecord(
            ObjectVersionId.Parse(reader.GetString(0)),
            reader.GetGuid(1),
            ehrId,
            kind,
            reader.GetInt32(3),
            precedingUid is null ? null : ObjectVersionId.Parse(precedingUid),
            reader.GetGuid(5),
            OpenEhrJson.Deserialize<AuditDetails>(reader.GetString(6)),
            reader.GetString(7),
            reader.GetUtcDateTimeOffset(8),
            dataJson is null ? null : ReadData(kind, dataJson));
    }

    private static Locatable ReadData(VersionedObjectKind kind, string json) =>
        kind switch
        {
            VersionedObjectKind.Composition => OpenEhrJson.Deserialize<Composition>(json),
            VersionedObjectKind.EhrStatus => OpenEhrJson.Deserialize<EhrStatus>(json),
            VersionedObjectKind.Folder => OpenEhrJson.Deserialize<Folder>(json),
            _ => throw new InvalidOperationException("Unknown versioned object kind."),
        };
}