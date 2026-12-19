// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// Builds the RM resources the EHR API answers with (ITS-REST 1.1.0, specifications-ITS-REST commit
/// <c>9d25ea783f790512e05f908ef743626b4f7e8d2c</c>, <c>ehr-validation.openapi.yaml</c>) from the Application's views, as
/// generated RM objects that <c>OpenEhrJson</c> writes. Every OBJECT_REF is in the <c>local</c> namespace, as the spec's
/// examples have it.
/// </summary>
internal static class OpenEhrRmResources
{
    private const string LocalNamespace = "local";

    /// <summary>
    /// The EHR resource (spec schema <c>Ehr</c>): <c>system_id</c>, <c>ehr_id</c>, <c>ehr_status</c> (an OBJECT_REF whose id
    /// is the latest EHR_STATUS version uid) and <c>time_created</c>. <c>ehr_access</c>, which the RM makes mandatory, is
    /// omitted: this server has no EHR_ACCESS. The RM's optional lists (<c>contributions</c>, <c>compositions</c>,
    /// <c>folders</c>) and <c>directory</c> are not in the spec's schema and are omitted too.
    /// </summary>
    public static Ehr Ehr(EhrView ehr) => new()
    {
        SystemId = new HierObjectId { Value = ehr.SystemId },
        EhrId = new HierObjectId { Value = ehr.EhrId.ToString("D") },
        EhrStatus = new ObjectRef { Id = ehr.EhrStatus.Uid, Namespace = LocalNamespace, Type = "EHR_STATUS" },
        TimeCreated = DateTime(ehr.TimeCreated),
    };

    /// <summary>
    /// The ORIGINAL_VERSION of <paramref name="version"/>: <c>uid</c>, <c>preceding_version_uid</c>, <c>contribution</c>
    /// (an OBJECT_REF to the CONTRIBUTION), <c>commit_audit</c>, <c>lifecycle_state</c> (coded in the openEHR terminology)
    /// and <c>data</c>, which a deleted version does not have.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The stored lifecycle state is not an openEHR version lifecycle state, or the data is not a <typeparamref name="T"/>:
    /// the store is inconsistent.
    /// </exception>
    public static OriginalVersion<T> OriginalVersion<T>(VersionView version)
        where T : Locatable => new()
    {
        Uid = version.Uid,
        PrecedingVersionUid = version.PrecedingVersionUid,
        Contribution = new ObjectRef
        {
            Id = new HierObjectId { Value = version.ContributionUid.ToString("D") },
            Namespace = LocalNamespace,
            Type = "CONTRIBUTION",
        },
        CommitAudit = version.CommitAudit,
        LifecycleState = LifecycleState(version.LifecycleState),
        Data = version.Data switch
        {
            null => null,
            T data => data,
            _ => throw new InvalidOperationException($"Version '{version.Uid}' holds a {version.Data.GetType().Name}, not a {typeof(T).Name}."),
        },
    };

    /// <summary>The VERSIONED_COMPOSITION (spec schema <c>VersionedComposition</c>).</summary>
    public static VersionedComposition VersionedComposition(VersionedObjectView versionedObject) => new()
    {
        Uid = new HierObjectId { Value = versionedObject.Uid.ToString("D") },
        OwnerId = EhrRef(versionedObject.EhrId),
        TimeCreated = DateTime(versionedObject.TimeCreated),
    };

    /// <summary>The VERSIONED_EHR_STATUS (spec schema <c>VersionedEhrStatus</c>).</summary>
    public static VersionedEhrStatus VersionedEhrStatus(VersionedObjectView versionedObject) => new()
    {
        Uid = new HierObjectId { Value = versionedObject.Uid.ToString("D") },
        OwnerId = EhrRef(versionedObject.EhrId),
        TimeCreated = DateTime(versionedObject.TimeCreated),
    };

    /// <summary>
    /// The CONTRIBUTION (spec schema <c>Contribution</c>): <c>uid</c>, <c>versions</c> (an OBJECT_REF per committed version,
    /// <c>id</c> its OBJECT_VERSION_ID and <c>type</c> its versioned object's RM type, even for a deleted version) and
    /// <c>audit</c>.
    /// </summary>
    public static Contribution Contribution(ContributionView contribution) => new()
    {
        Uid = new HierObjectId { Value = contribution.Uid.ToString("D") },
        Versions =
        [
            .. contribution.Versions.Select(version => new ObjectRef
            {
                Id = version.Uid,
                Namespace = LocalNamespace,
                Type = version.Kind switch
                {
                    VersionedObjectKind.Composition => "COMPOSITION",
                    VersionedObjectKind.EhrStatus => "EHR_STATUS",
                    VersionedObjectKind.Folder => "FOLDER",
                    _ => throw new InvalidOperationException($"Contribution '{contribution.Uid}' holds a version of an unknown kind; the store is inconsistent."),
                },
            }),
        ],
        Audit = contribution.Audit,
    };

    // Millisecond precision with the offset, as the Application writes time_committed.
    private static DvDateTime DateTime(DateTimeOffset time) =>
        new() { Value = time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture) };

    private static ObjectRef EhrRef(Guid ehrId) => new()
    {
        Id = new HierObjectId { Value = ehrId.ToString("D") },
        Namespace = LocalNamespace,
        Type = "EHR",
    };

    private static DvCodedText LifecycleState(string code) => new()
    {
        Value = OpenEhrTerms.TryGetLifecycleStateRubric(code, out string? rubric)
            ? rubric
            : throw new InvalidOperationException($"'{code}' is not a version lifecycle state; the store is inconsistent."),
        DefiningCode = new CodePhrase
        {
            TerminologyId = new TerminologyId { Value = OpenEhrTerms.TerminologyId },
            CodeString = code,
        },
    };
}
