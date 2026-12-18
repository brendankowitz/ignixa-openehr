// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Builders for version, contribution and ingestion writes. The <c>...Version</c> methods build one
/// <see cref="VersionWrite"/> for composing multi-version contributions; the others build a single-version
/// <see cref="ContributionWrite"/>. The new version's uid is <c>objectUid::test-system::trunk</c> and is also set as the
/// data's <c>uid</c>; an update or delete follows version <c>trunk - 1</c> unless a preceding version is given.
/// </summary>
public static class OpenEhrTestWrites
{
    /// <summary>The default FHIR source endpoint of <see cref="SourceVersion"/>.</summary>
    public const string SourceEndpoint = "https://fhir.example/r4";

    public static VersionWrite CreateCompositionVersion(
        Guid compositionUid, DateTimeOffset time, string name = "Test composition", string templateId = OpenEhrTestRm.TemplateId)
    {
        ObjectVersionId uid = OpenEhrTestRm.VersionId(compositionUid, 1);
        return new VersionWrite(
            VersionedObjectKind.Composition,
            compositionUid,
            VersionOperation.Create,
            uid,
            null,
            OpenEhrTestRm.Audit(time),
            OpenEhrTerms.Complete,
            time,
            WithUid(OpenEhrTestRm.Composition(name, templateId), uid));
    }

    public static VersionWrite UpdateCompositionVersion(
        Guid compositionUid,
        int trunk,
        DateTimeOffset time,
        string name = "Test composition",
        ObjectVersionId? expectedPreceding = null,
        string templateId = OpenEhrTestRm.TemplateId)
    {
        ObjectVersionId uid = OpenEhrTestRm.VersionId(compositionUid, trunk);
        return new VersionWrite(
            VersionedObjectKind.Composition,
            compositionUid,
            VersionOperation.Update,
            uid,
            expectedPreceding ?? OpenEhrTestRm.VersionId(compositionUid, trunk - 1),
            OpenEhrTestRm.Audit(time, OpenEhrTerms.Modification, OpenEhrTerms.ModificationRubric),
            OpenEhrTerms.Complete,
            time,
            WithUid(OpenEhrTestRm.Composition(name, templateId), uid));
    }

    public static VersionWrite DeleteCompositionVersion(
        Guid compositionUid,
        int trunk,
        DateTimeOffset time,
        ObjectVersionId? expectedPreceding = null) =>
        new(
            VersionedObjectKind.Composition,
            compositionUid,
            VersionOperation.Delete,
            OpenEhrTestRm.VersionId(compositionUid, trunk),
            expectedPreceding ?? OpenEhrTestRm.VersionId(compositionUid, trunk - 1),
            OpenEhrTestRm.Audit(time, OpenEhrTerms.Deleted, OpenEhrTerms.DeletedRubric),
            OpenEhrTerms.LifecycleDeleted,
            time,
            null);

    public static VersionWrite CreateEhrStatusVersion(
        Guid statusUid,
        SubjectKey? subject,
        DateTimeOffset time,
        bool isModifiable = true,
        string scheme = OpenEhrTestRm.SubjectScheme,
        string partyType = OpenEhrTestRm.SubjectPartyType)
    {
        ObjectVersionId uid = OpenEhrTestRm.VersionId(statusUid, 1);
        return new VersionWrite(
            VersionedObjectKind.EhrStatus,
            statusUid,
            VersionOperation.Create,
            uid,
            null,
            OpenEhrTestRm.Audit(time),
            OpenEhrTerms.Complete,
            time,
            WithUid(OpenEhrTestRm.EhrStatus(subject, isModifiable, scheme: scheme, partyType: partyType), uid));
    }

    public static VersionWrite UpdateEhrStatusVersion(
        Guid statusUid,
        int trunk,
        SubjectKey? subject,
        DateTimeOffset time,
        ObjectVersionId? expectedPreceding = null,
        bool isModifiable = true,
        string scheme = OpenEhrTestRm.SubjectScheme,
        string partyType = OpenEhrTestRm.SubjectPartyType)
    {
        ObjectVersionId uid = OpenEhrTestRm.VersionId(statusUid, trunk);
        return new VersionWrite(
            VersionedObjectKind.EhrStatus,
            statusUid,
            VersionOperation.Update,
            uid,
            expectedPreceding ?? OpenEhrTestRm.VersionId(statusUid, trunk - 1),
            OpenEhrTestRm.Audit(time, OpenEhrTerms.Modification, OpenEhrTerms.ModificationRubric),
            OpenEhrTerms.Complete,
            time,
            WithUid(OpenEhrTestRm.EhrStatus(subject, isModifiable, scheme: scheme, partyType: partyType), uid));
    }

    public static VersionWrite CreateFolderVersion(Guid folderUid, DateTimeOffset time, string name = "root")
    {
        ObjectVersionId uid = OpenEhrTestRm.VersionId(folderUid, 1);
        return new VersionWrite(
            VersionedObjectKind.Folder,
            folderUid,
            VersionOperation.Create,
            uid,
            null,
            OpenEhrTestRm.Audit(time),
            OpenEhrTerms.Complete,
            time,
            WithUid(OpenEhrTestRm.Folder(name), uid));
    }

    public static VersionWrite UpdateFolderVersion(
        Guid folderUid, int trunk, DateTimeOffset time, string name = "root", ObjectVersionId? expectedPreceding = null)
    {
        ObjectVersionId uid = OpenEhrTestRm.VersionId(folderUid, trunk);
        return new VersionWrite(
            VersionedObjectKind.Folder,
            folderUid,
            VersionOperation.Update,
            uid,
            expectedPreceding ?? OpenEhrTestRm.VersionId(folderUid, trunk - 1),
            OpenEhrTestRm.Audit(time, OpenEhrTerms.Modification, OpenEhrTerms.ModificationRubric),
            OpenEhrTerms.Complete,
            time,
            WithUid(OpenEhrTestRm.Folder(name), uid));
    }

    public static VersionWrite DeleteFolderVersion(
        Guid folderUid, int trunk, DateTimeOffset time, ObjectVersionId? expectedPreceding = null) =>
        new(
            VersionedObjectKind.Folder,
            folderUid,
            VersionOperation.Delete,
            OpenEhrTestRm.VersionId(folderUid, trunk),
            expectedPreceding ?? OpenEhrTestRm.VersionId(folderUid, trunk - 1),
            OpenEhrTestRm.Audit(time, OpenEhrTerms.Deleted, OpenEhrTerms.DeletedRubric),
            OpenEhrTerms.LifecycleDeleted,
            time,
            null);

    /// <summary>Wraps <paramref name="versions"/> in a contribution to <paramref name="ehrId"/>.</summary>
    public static ContributionWrite Contribution(
        Guid ehrId,
        DateTimeOffset time,
        IReadOnlyList<VersionWrite> versions,
        NewEhrWrite? newEhr = null,
        Guid? uid = null) =>
        new(uid ?? Guid.NewGuid(), ehrId, OpenEhrTestRm.Audit(time), time, versions, newEhr);

    /// <summary>Creates an EHR with its EHR_STATUS version 1 and the first contribution.</summary>
    public static ContributionWrite NewEhr(
        Guid ehrId, Guid statusUid, SubjectKey? subject, DateTimeOffset time, bool isModifiable = true) =>
        Contribution(
            ehrId,
            time,
            [CreateEhrStatusVersion(statusUid, subject, time, isModifiable)],
            new NewEhrWrite(ehrId, OpenEhrTestRm.SystemId, time));

    public static ContributionWrite CreateComposition(
        Guid ehrId,
        Guid compositionUid,
        DateTimeOffset time,
        string name = "Test composition",
        string templateId = OpenEhrTestRm.TemplateId) =>
        Contribution(ehrId, time, [CreateCompositionVersion(compositionUid, time, name, templateId)]);

    public static ContributionWrite UpdateComposition(
        Guid ehrId,
        Guid compositionUid,
        int trunk,
        DateTimeOffset time,
        string name = "Test composition",
        string templateId = OpenEhrTestRm.TemplateId) =>
        Contribution(ehrId, time, [UpdateCompositionVersion(compositionUid, trunk, time, name, templateId: templateId)]);

    public static ContributionWrite DeleteComposition(Guid ehrId, Guid compositionUid, int trunk, DateTimeOffset time) =>
        Contribution(ehrId, time, [DeleteCompositionVersion(compositionUid, trunk, time)]);

    public static ContributionWrite UpdateEhrStatus(
        Guid ehrId, Guid statusUid, int trunk, SubjectKey? subject, DateTimeOffset time) =>
        Contribution(ehrId, time, [UpdateEhrStatusVersion(statusUid, trunk, subject, time)]);

    public static ContributionWrite CreateFolder(Guid ehrId, Guid folderUid, DateTimeOffset time, string name = "root") =>
        Contribution(ehrId, time, [CreateFolderVersion(folderUid, time, name)]);

    public static ContributionWrite UpdateFolder(Guid ehrId, Guid folderUid, int trunk, DateTimeOffset time, string name = "root") =>
        Contribution(ehrId, time, [UpdateFolderVersion(folderUid, trunk, time, name)]);

    public static ContributionWrite DeleteFolder(Guid ehrId, Guid folderUid, int trunk, DateTimeOffset time) =>
        Contribution(ehrId, time, [DeleteFolderVersion(folderUid, trunk, time)]);

    /// <summary>Creates the key of version <paramref name="versionId"/> of source resource <paramref name="logicalId"/>.</summary>
    public static SourceVersionKey SourceVersion(
        string logicalId = "obs-1", string versionId = "1", string sourceEndpoint = SourceEndpoint) =>
        new(new SourceResourceKey(sourceEndpoint, "Observation", logicalId), versionId);

    /// <summary>Creates an ingestion write for <paramref name="receipt"/>, with an association when a target is given.</summary>
    public static IngestionWrite Ingestion(
        SourceVersionKey receipt,
        Guid? ehrId = null,
        Guid? versionedObjectUid = null,
        DateTimeOffset? checkpoint = null) =>
        new(
            receipt,
            ehrId is null || versionedObjectUid is null
                ? null
                : new SourceAssociation(receipt.Resource, ehrId.Value, versionedObjectUid.Value),
            checkpoint);

    private static T WithUid<T>(T data, ObjectVersionId uid)
        where T : Locatable
    {
        data.Uid = uid;
        return data;
    }
}
