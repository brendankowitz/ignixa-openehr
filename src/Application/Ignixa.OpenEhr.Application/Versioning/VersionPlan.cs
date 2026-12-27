// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// One version a request asks to commit, with its input validated but the store not yet consulted. The factories turn
/// every user-input mistake into an error, so that <see cref="ContributionCommitter"/> only ever builds well-formed
/// <c>VersionWrite</c>s: a request error (uids, audit input, the operation's shape) is <see cref="OpenEhrProblem.Invalid"/>,
/// content that decodes but breaks an RM rule is <see cref="OpenEhrProblem.Unprocessable"/>, and a plan with both is
/// Invalid listing the request errors, then the content errors. A contribution version is planned into a
/// <see cref="VersionPlanning"/>, which keeps the two kinds of error apart and names the target even when there are errors.
/// Errors name the field and the rule it breaks, never the
/// submitted value. <see cref="Data"/> is the plan's own copy of the caller's content (see
/// <see cref="ContentSnapshot"/>), so the server may complete it without touching the caller's object.
/// </summary>
/// <param name="Operation">What the version does.</param>
/// <param name="Kind">The kind the target must have.</param>
/// <param name="TargetUid">
/// The versioned object to version: null for a create, and for an update of the EHR's own EHR_STATUS through its route
/// when the EHR was not found while planning (the committer then resolves it from the EHR).
/// </param>
/// <param name="Preceding">
/// The version the caller says is the latest, read while planning; null exactly for a create. Its object is the one
/// the preceding version uid names, which <paramref name="TargetUid"/> need not be (the committer then finds it stale).
/// </param>
/// <param name="Data">
/// The content; null exactly for a delete. For an EHR_STATUS, the subject the EHR is linked to is the one the stored
/// status names (the store derives it from the snapshot it stores); it is not carried separately.
/// </param>
/// <param name="Audit">The resolved commit audit and lifecycle state.</param>
/// <param name="KindSource">
/// Where <paramref name="Kind"/> comes from: the route asserted it (a target of another kind is then "not found"), the
/// content implies it (a target of another kind is then invalid input), or, for a contribution delete without content,
/// the stored preceding version decides it (see <see cref="VersionKindSource.Preceding"/>).
/// </param>
internal sealed record VersionPlan(
    VersionOperation Operation,
    VersionedObjectKind Kind,
    Guid? TargetUid,
    PrecedingVersion? Preceding,
    Locatable? Data,
    VersionAudit Audit,
    VersionKindSource KindSource)
{
    /// <summary>The request error of a contribution version that creates or updates without data.</summary>
    public const string DataRequired = "data is required to create or update a version.";

    /// <summary>The request error of a simplified-format contribution version that deletes with data.</summary>
    public const string DeletionWithData = "A deletion (change_type 523) carries no data.";

    /// <summary>Gets the canonical uid of <see cref="Preceding"/>; null exactly for a create.</summary>
    public ObjectVersionId? PrecedingVersionUid => Preceding?.Uid;

    /// <summary>
    /// Gets the uid of the versioned object this plan creates, minted with the plan so that its version uid
    /// (<see cref="VersionUid"/>) is known before the commit. Plans that do not create ignore it.
    /// </summary>
    public Guid NewObjectUid { get; } = Guid.NewGuid();

    /// <summary>
    /// Returns the uid the committed version has when <paramref name="systemId"/> is the tenant's system id: version 1 of
    /// <see cref="NewObjectUid"/> for a create, otherwise the version after <see cref="PrecedingVersionUid"/>. The commit
    /// succeeds only while the preceding version is the latest (the committer checks it, and the store again atomically),
    /// so a committed version always has this uid. Null when the preceding version is trunk version
    /// <see cref="int.MaxValue"/>, the last an OBJECT_VERSION_ID can carry, which no version can follow: such a plan never
    /// commits. It is valid input all the same, so the committer answers it from the store like any other: a stale or
    /// missing preceding version as usual, and the latest one as <see cref="OpenEhrProblem.Invalid"/>.
    /// The uid is built from the parts read while planning (<see cref="PrecedingVersion.Next"/>), so the preceding
    /// version uid is not parsed again, and a plan that never commits allocates nothing here.
    /// </summary>
    public ObjectVersionId? VersionUid(string systemId) => Operation == VersionOperation.Create
        ? ObjectVersionId.Create(NewObjectUid.ToString("D"), systemId, 1)
        : Preceding!.Next(systemId);

    public static OpenEhrResult<VersionPlan> NewComposition(Composition composition, AuditInput audit)
    {
        List<string> errors = [];
        List<string> contentErrors = [];
        Composition? data = ValidatedCopy(composition, VersionOperation.Create, contentErrors);
        return Combine(null, errors, contentErrors, VersionOperation.Create, audit, a => new VersionPlan(
            VersionOperation.Create, VersionedObjectKind.Composition, null, null, data, a, VersionKindSource.Route)).ToResult();
    }

    /// <summary>
    /// As <see cref="NewComposition(Composition, AuditInput)"/>, but the plan's copy is read from <paramref name="content"/>,
    /// the composition's canonical JSON as the caller already took it (bounded, see <see cref="CanonicalSnapshot"/>), so the
    /// composition is not serialized again, and the audit is <paramref name="version"/>'s, captured once for every attempt.
    /// The copy's root uid is dropped, as for any create.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="version"/> was not captured for a create.</exception>
    public static OpenEhrResult<VersionPlan> NewComposition(CanonicalSnapshot content, VersionDescriptor version)
    {
        ArgumentNullException.ThrowIfNull(content);
        OpenEhrResult<VersionAudit> audit = AuditFor(version, VersionOperation.Create);
        List<string> contentErrors = [];
        Composition? copy = ReadCopy(content, VersionOperation.Create, contentErrors);
        Composition? data = copy is null ? null : Validated(copy, contentErrors);
        return Combine(null, [], contentErrors, audit, a => new VersionPlan(
            VersionOperation.Create, VersionedObjectKind.Composition, null, null, data, a, VersionKindSource.Route)).ToResult();
    }

    public static OpenEhrResult<VersionPlan> NewEhrStatus(EhrStatus status, AuditInput audit)
    {
        List<string> errors = [];
        List<string> contentErrors = [];
        EhrStatus? data = ValidatedStatusCopy(status, VersionOperation.Create, errors, contentErrors);
        return Combine(null, errors, contentErrors, VersionOperation.Create, audit, a => new VersionPlan(
            VersionOperation.Create, VersionedObjectKind.EhrStatus, null, null, data, a, VersionKindSource.Route)).ToResult();
    }

    public static OpenEhrResult<VersionPlan> CompositionUpdate(
        Guid targetUid, ObjectVersionId precedingVersionUid, Composition composition, AuditInput audit)
    {
        ArgumentNullException.ThrowIfNull(composition);
        List<string> errors = [];
        List<string> contentErrors = [];
        PrecedingVersion? preceding = ReadPreceding(precedingVersionUid, errors, out _);
        AddError(errors, CheckDeclaredUid(composition, targetUid));
        Composition? data = ValidatedCopy(composition, VersionOperation.Update, contentErrors);
        return Combine(targetUid, errors, contentErrors, VersionOperation.Update, audit, a => new VersionPlan(
            VersionOperation.Update, VersionedObjectKind.Composition, targetUid, preceding, data, a, VersionKindSource.Route)).ToResult();
    }

    /// <summary>
    /// As <see cref="CompositionUpdate(Guid, ObjectVersionId, Composition, AuditInput)"/>, but the plan's copy is read from
    /// <paramref name="content"/>, as for <see cref="NewComposition(CanonicalSnapshot, VersionDescriptor)"/>, and the
    /// preceding version uid and the audit are <paramref name="version"/>'s, captured once for every attempt; the declared
    /// uid is checked on that copy, which carries it as given.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="version"/> was not captured for an update of a preceding version.</exception>
    public static OpenEhrResult<VersionPlan> CompositionUpdate(Guid targetUid, VersionDescriptor version, CanonicalSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        OpenEhrResult<VersionAudit> audit = AuditFor(version, VersionOperation.Update);
        ObjectVersionId precedingVersionUid = version.PrecedingVersionUid
            ?? throw new ArgumentException("An update needs the preceding version it replaces.", nameof(version));
        List<string> errors = [];
        List<string> contentErrors = [];
        PrecedingVersion? preceding = ReadPreceding(precedingVersionUid, errors, out _);
        Composition? copy = ReadCopy(content, VersionOperation.Update, contentErrors);
        if (copy is not null)
        {
            AddError(errors, CheckDeclaredUid(copy, targetUid));
        }

        Composition? data = copy is null ? null : Validated(copy, contentErrors);
        return Combine(targetUid, errors, contentErrors, audit, a => new VersionPlan(
            VersionOperation.Update, VersionedObjectKind.Composition, targetUid, preceding, data, a, VersionKindSource.Route)).ToResult();
    }

    public static OpenEhrResult<VersionPlan> CompositionDelete(ObjectVersionId precedingVersionUid, AuditInput audit)
    {
        List<string> errors = [];
        PrecedingVersion? preceding = ReadPreceding(precedingVersionUid, errors, out Guid? target);
        return Combine(target, errors, [], VersionOperation.Delete, audit, a => new VersionPlan(
            VersionOperation.Delete, VersionedObjectKind.Composition, preceding!.ObjectUid, preceding, null, a, VersionKindSource.Route)).ToResult();
    }

    /// <summary>
    /// Plans the create of an EHR's directory: <paramref name="folder"/> within <paramref name="rules"/>' bounds (checked
    /// on the caller's object before it is copied), then the RM rules and the directory rules on the plan's copy, every
    /// failure a content error. The server assigns the uid, as for a COMPOSITION create.
    /// </summary>
    public static OpenEhrResult<VersionPlan> NewFolder(Folder folder, AuditInput audit, DirectoryRules rules)
    {
        List<string> contentErrors = [];
        Folder? data = ValidatedFolderCopy(folder, VersionOperation.Create, rules, contentErrors);
        return Combine(null, [], contentErrors, VersionOperation.Create, audit, a => new VersionPlan(
            VersionOperation.Create, VersionedObjectKind.Folder, null, null, data, a, VersionKindSource.Route)).ToResult();
    }

    /// <summary>
    /// Plans an update of the EHR's directory <paramref name="directoryUid"/> (null when the EHR has none, or does not
    /// exist: the caller answers that once the request is valid, and never commits such a plan). The content's uid is
    /// checked against the directory as a COMPOSITION's is against its object, and the content as for <see cref="NewFolder"/>.
    /// A preceding version of another object is not an error here: the committer finds it stale.
    /// </summary>
    public static OpenEhrResult<VersionPlan> FolderUpdate(
        Guid? directoryUid, ObjectVersionId precedingVersionUid, Folder folder, AuditInput audit, DirectoryRules rules)
    {
        ArgumentNullException.ThrowIfNull(folder);
        List<string> errors = [];
        List<string> contentErrors = [];
        PrecedingVersion? preceding = ReadPreceding(precedingVersionUid, errors, out _);
        AddError(errors, CheckDeclaredUid(folder, directoryUid));
        Folder? data = ValidatedFolderCopy(folder, VersionOperation.Update, rules, contentErrors);
        return Combine(directoryUid, errors, contentErrors, VersionOperation.Update, audit, a => new VersionPlan(
            VersionOperation.Update, VersionedObjectKind.Folder, directoryUid, preceding, data, a, VersionKindSource.Route)).ToResult();
    }

    /// <summary>
    /// Plans the deletion of the EHR's directory <paramref name="directoryUid"/> (null as for <see cref="FolderUpdate"/>).
    /// Unlike a composition delete, the target is the directory, not the object the preceding version names, so a
    /// preceding version of another object is stale rather than not found.
    /// </summary>
    public static OpenEhrResult<VersionPlan> FolderDelete(Guid? directoryUid, ObjectVersionId precedingVersionUid, AuditInput audit)
    {
        List<string> errors = [];
        PrecedingVersion? preceding = ReadPreceding(precedingVersionUid, errors, out _);
        return Combine(directoryUid, errors, [], VersionOperation.Delete, audit, a => new VersionPlan(
            VersionOperation.Delete, VersionedObjectKind.Folder, directoryUid, preceding, null, a, VersionKindSource.Route)).ToResult();
    }

    /// <summary>
    /// Plans an update of the EHR's own EHR_STATUS through its route. <paramref name="statusUid"/> is the EHR's status
    /// (null when the EHR was not found): the declared uid is checked against it here, with the other request errors,
    /// so a uid that does not name the status is invalid input even when the content is also unprocessable.
    /// </summary>
    public static OpenEhrResult<VersionPlan> EhrStatusUpdate(
        Guid? statusUid, ObjectVersionId precedingVersionUid, EhrStatus status, AuditInput audit)
    {
        ArgumentNullException.ThrowIfNull(status);
        List<string> errors = [];
        List<string> contentErrors = [];
        PrecedingVersion? preceding = ReadPreceding(precedingVersionUid, errors, out _);
        AddError(errors, CheckDeclaredUid(status, statusUid));
        EhrStatus? data = ValidatedStatusCopy(status, VersionOperation.Update, errors, contentErrors);
        return Combine(statusUid, errors, contentErrors, VersionOperation.Update, audit, a => new VersionPlan(
            VersionOperation.Update, VersionedObjectKind.EhrStatus, statusUid, preceding, data, a, VersionKindSource.Route)).ToResult();
    }

    /// <summary>
    /// Plans a contribution version. Its change type decides the operation; the target is the object of its preceding
    /// version; the kind is implied by the content, a FOLDER's checked within <paramref name="rules"/> as on the directory
    /// requests. A delete's content is not kept: a FOLDER makes it a delete of the directory, a COMPOSITION or other
    /// content a delete of a composition, and a delete without content takes the kind of its stored preceding version
    /// (<see cref="VersionKindSource.Preceding"/>); either way the stored kind must match. The target is reported
    /// whenever the preceding version uid names one, even when the version has errors, so that the contribution can
    /// detect two versions of one object.
    /// </summary>
    public static VersionPlanning ContributionVersion(ContributionVersionInput input, DirectoryRules rules)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(rules);
        return ContributionVersion(VersionDescriptor.ForContributionVersion(input.PrecedingVersionUid, input.Audit), (operation, preceding, errors, contentErrors) =>
        {
            if (operation == VersionOperation.Update && preceding is not null && input.Data is Composition or EhrStatus or Folder)
            {
                AddError(errors, CheckDeclaredUid(input.Data, preceding.ObjectUid));
            }

            return ReadContributionData(operation, input.Data, rules, errors, contentErrors);
        });
    }

    /// <summary>
    /// As <see cref="ContributionVersion(ContributionVersionInput, DirectoryRules)"/> for a version whose data is a
    /// COMPOSITION, whose copy is read from <paramref name="content"/>, its canonical JSON as the caller already took it
    /// (bounded, see <see cref="CanonicalSnapshot"/>), so the composition is not serialized again; a create's copy loses its
    /// root uid and an update's declared uid is checked on the copy, as for <see cref="CompositionUpdate(Guid, VersionDescriptor, CanonicalSnapshot)"/>.
    /// A deletion carries no data, so content given with one is a request error rather than ignored. The kind is the
    /// content's (<see cref="VersionKindSource.Content"/>): such a version never names the directory.
    /// </summary>
    public static VersionPlanning ContributionVersion(VersionDescriptor version, CanonicalSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return ContributionVersion(version, (operation, preceding, errors, contentErrors) =>
        {
            if (operation == VersionOperation.Delete)
            {
                errors.Add(DeletionWithData);
                return (VersionedObjectKind.Composition, null, VersionKindSource.Content);
            }

            Composition? copy = ReadCopy(content, operation, contentErrors);
            if (copy is null)
            {
                return (VersionedObjectKind.Composition, null, VersionKindSource.Content);
            }

            if (operation == VersionOperation.Update && preceding is not null)
            {
                AddError(errors, CheckDeclaredUid(copy, preceding.ObjectUid));
            }

            return (VersionedObjectKind.Composition, Validated(copy, contentErrors), VersionKindSource.Content);
        });
    }

    /// <summary>
    /// As <see cref="ContributionVersion(VersionDescriptor, CanonicalSnapshot)"/> for a version without data: a
    /// deletion of a COMPOSITION, whose kind stays the composition its simplified-format request implies
    /// (<see cref="VersionKindSource.Content"/>), so a preceding version of another kind, the directory's included, is a
    /// kind mismatch and never deleted; a create or update is the request error <see cref="DataRequired"/>.
    /// </summary>
    public static VersionPlanning ContributionVersion(VersionDescriptor version) =>
        ContributionVersion(version, (operation, _, errors, _) =>
        {
            if (operation != VersionOperation.Delete)
            {
                errors.Add(DataRequired);
            }

            return (VersionedObjectKind.Composition, null, VersionKindSource.Content);
        });

    // The operation, the preceding version and the audit of a contribution version, as captured, with readData reading its
    // content for the operation (request errors to the first list, content errors to the second) and saying where its kind
    // comes from.
    private static VersionPlanning ContributionVersion(
        VersionDescriptor version,
        Func<VersionOperation, PrecedingVersion?, List<string>, List<string>, (VersionedObjectKind Kind, Locatable? Data, VersionKindSource Source)> readData)
    {
        ArgumentNullException.ThrowIfNull(version);
        List<string> errors = [];
        List<string> contentErrors = [];
        ObjectVersionId? precedingVersionUid = version.PrecedingVersionUid;
        OpenEhrResult<VersionOperation> operationResult = version.Operation;
        if (!operationResult.IsSuccess)
        {
            // CommitAudits reports only invalid input. Without an operation nothing else can be planned, but the
            // preceding version uid still names the target.
            errors.AddRange(((OpenEhrProblem.Invalid)operationResult.Problem).Errors);
            Guid? named = null;
            if (precedingVersionUid is not null)
            {
                _ = ReadPreceding(precedingVersionUid, errors, out named);
            }

            return VersionPlanning.Failed(named, errors, contentErrors);
        }

        VersionOperation operation = operationResult.Value;
        PrecedingVersion? preceding = ReadContributionPreceding(operation, precedingVersionUid, errors, out Guid? target);
        (VersionedObjectKind kind, Locatable? data, VersionKindSource source) = readData(operation, preceding, errors, contentErrors);
        return Combine(target, errors, contentErrors, version.Audit!, a => new VersionPlan(
            operation, kind, preceding?.ObjectUid, preceding, data, a, source));
    }

    /// <summary>
    /// ITS-REST: content sent to update a versioned object may carry a uid, but it must name that object: an
    /// OBJECT_VERSION_ID whose object id is the object, or a HIER_OBJECT_ID that is the object's bare UUID (UUIDs compare
    /// case-insensitively). A HIER_OBJECT_ID with an extension is rejected even when its root is the object, since this
    /// server mints versioned object uids without one, so <c>uuid::ext</c> names a different object. Returns the error,
    /// or null when the content has no uid or names <paramref name="target"/>. When the target is not known (null), only
    /// a uid that can name no object of this server is an error. The server replaces the uid either way.
    /// </summary>
    public static string? CheckDeclaredUid(Locatable data, Guid? target)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Uid is not { } uid)
        {
            return null;
        }

        string? objectId = uid switch
        {
            ObjectVersionId => ObjectVersionId.TryParse(uid.Value, out ObjectVersionId? version) ? version.ObjectIdPart : null,
            HierObjectId => HierObjectId.TryParse(uid.Value, out HierObjectId? hierId) && hierId.Extension is null ? hierId.Root : null,
            _ => null,
        };
        string type = data switch
        {
            EhrStatus => "EHR_STATUS",
            Folder => "FOLDER",
            _ => "COMPOSITION",
        };
        return UuidText.TryParse(objectId, out Guid named) && (target is null || named == target)
            ? null
            : $"{type}.uid does not name the versioned object being updated.";
    }

    private static void AddError(List<string> errors, string? error)
    {
        if (error is not null)
        {
            errors.Add(error);
        }
    }

    /// <summary>
    /// Returns the plan's validated copy of <paramref name="content"/>, or null with the reasons in
    /// <paramref name="errors"/>. A create's snapshot omits the root uid, which the server assigns.
    /// The validator sees only the JSON reader's containers, exactly as supplied.
    /// </summary>
    private static T? ValidatedCopy<T>(T content, VersionOperation operation, List<string> errors)
        where T : Locatable
    {
        ArgumentNullException.ThrowIfNull(content);

        // The serializer and the validator throw for an object whose own type is not a registered RM type, and an
        // in-process caller can pass an unregistered CLR subtype; that is invalid input like any other. Objects of such
        // types nested deeper fail the copy below, at their path.
        if (!RmTypeRegistry.TryGetByClrType(content.GetType(), out RmTypeInfo? type))
        {
            errors.Add("/: the content is not of a registered RM type.");
            return null;
        }

        T copy;
        try
        {
            copy = ContentSnapshot.Of(operation == VersionOperation.Create ? ShallowCopyWithoutUid(content, type) : content);
        }
        catch (OpenEhrJsonException ex)
        {
            // The serializer's reason may quote the offending value (a number, a string, a key), which can be patient
            // data, so the error names only where the problem is, never what the data is.
            errors.Add(CannotBeRepresented(ex));
            return null;
        }

        return Validated(copy, errors);
    }

    // The plan's copy read from content the caller already took the canonical JSON of; a create's copy loses its root uid,
    // which the server assigns, as ShallowCopyWithoutUid omits it from the other copies.
    private static Composition? ReadCopy(CanonicalSnapshot content, VersionOperation operation, List<string> errors)
    {
        Composition copy;
        try
        {
            copy = content.Read<Composition>();
        }
        catch (OpenEhrJsonException ex)
        {
            errors.Add(CannotBeRepresented(ex));
            return null;
        }

        if (operation == VersionOperation.Create)
        {
            copy.Uid = null;
        }

        return copy;
    }

    private static string CannotBeRepresented(OpenEhrJsonException ex) =>
        $"{ContentSnapshot.SafeJsonPath(ex.JsonPath)}: the content cannot be represented in canonical JSON.";

    // The plan's own copy, validated: null with the reasons in errors when the RM refuses it.
    private static T? Validated<T>(T copy, List<string> errors)
        where T : Locatable
    {
        // Validate, not only CheckMandatory: the RM lexical forms and invariants hold whatever template constrains the
        // content (template-level validation is separate). Its messages name the type, attribute and rule, never the value.
        List<string> invalid = [.. RmValidator.Validate(copy).Select(issue => $"{ContentSnapshot.SafeRmPath(issue.Path)}: {issue.Message}")];
        if (invalid.Count > 0)
        {
            errors.AddRange(invalid);
            return null;
        }

        return copy;
    }

    /// <summary>
    /// The one path every EHR_STATUS write is validated through (create, create with id, update, contribution version).
    /// A status without a subject is a request error (the RM makes the subject mandatory), reported before the content
    /// is checked and instead of it: nothing defaults it. The other EHR_STATUS rules and the RM validation report content errors.
    /// </summary>
    private static EhrStatus? ValidatedStatusCopy(
        EhrStatus status, VersionOperation operation, List<string> errors, List<string> contentErrors)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (status.Subject is null)
        {
            errors.Add(EhrStatusRules.SubjectMissing);
            return null;
        }

        EhrStatusRules.Check(status, contentErrors);
        return ValidatedCopy(status, operation, contentErrors);
    }

    /// <summary>
    /// The one path every directory write's content is validated through. The bounds are checked on the caller's object
    /// first, before the copy serialises it, so an oversized or cyclic FOLDER is refused after a bounded walk; then the copy
    /// is RM-validated, and only a copy the RM accepts is checked against the directory rules, so no rule is reported twice.
    /// The errors are capped (<see cref="DirectoryRules.Capped"/>), since a FOLDER within the bounds can still hold a great
    /// many items.
    /// </summary>
    private static Folder? ValidatedFolderCopy(Folder folder, VersionOperation operation, DirectoryRules rules, List<string> contentErrors)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.CheckBounds(folder) is { } exceeded)
        {
            contentErrors.Add(exceeded);
            return null;
        }

        List<string> found = [];
        if (ValidatedCopy(folder, operation, found) is { } copy)
        {
            DirectoryRules.CheckStructure(copy, found);
            if (found.Count == 0)
            {
                return copy;
            }
        }

        contentErrors.AddRange(DirectoryRules.Capped(found));
        return null;
    }

    // Omit the attribute, not the uid instance: a nested reference to that same instance must still be serialized.
    private static T ShallowCopyWithoutUid<T>(T content, RmTypeInfo type)
        where T : Locatable
    {
        var root = (T)type.Create();
        foreach (RmAttributeInfo attribute in type.Attributes)
        {
            if (attribute.Name != "uid")
            {
                attribute.Set(root, attribute.Get(content));
            }
        }

        return root;
    }

    private static PrecedingVersion? ReadContributionPreceding(
        VersionOperation operation, ObjectVersionId? uid, List<string> errors, out Guid? target)
    {
        target = null;
        if (operation == VersionOperation.Create)
        {
            if (uid is not null)
            {
                errors.Add("A creation (change_type 249) has no preceding_version_uid.");
            }

            return null;
        }

        if (uid is null)
        {
            errors.Add("An update or delete needs the preceding_version_uid it replaces.");
            return null;
        }

        return ReadPreceding(uid, errors, out target);
    }

    // The content's kind for the operation is a request error; what the content itself says is a content error. The
    // explicit delete arms come first: a delete keeps no content, but FOLDER content names the kind it deletes (the
    // committer refuses a preceding version of another kind rather than deleting whatever it names), and no content leaves
    // the kind to the stored preceding version.
    private static (VersionedObjectKind Kind, Locatable? Data, VersionKindSource Source) ReadContributionData(
        VersionOperation operation, Locatable? data, DirectoryRules rules, List<string> errors, List<string> contentErrors)
    {
        switch (operation, data)
        {
            case (VersionOperation.Delete, null):
                return (VersionedObjectKind.Composition, null, VersionKindSource.Preceding);
            case (VersionOperation.Delete, Folder):
                return (VersionedObjectKind.Folder, null, VersionKindSource.Content);
            case (VersionOperation.Delete, _):
                return (VersionedObjectKind.Composition, null, VersionKindSource.Content);
            case (_, Folder folder):
                return (VersionedObjectKind.Folder, ValidatedFolderCopy(folder, operation, rules, contentErrors), VersionKindSource.Content);
            case (_, Composition composition):
                return (VersionedObjectKind.Composition, ValidatedCopy(composition, operation, contentErrors), VersionKindSource.Content);
            case (VersionOperation.Update, EhrStatus status):
                return (VersionedObjectKind.EhrStatus, ValidatedStatusCopy(status, operation, errors, contentErrors), VersionKindSource.Content);
            case (_, EhrStatus):
                errors.Add("An EHR_STATUS is created only with its EHR; a contribution can only update it.");
                break;
            case (_, null):
                errors.Add(DataRequired);
                break;
            default:
                errors.Add("data must be a COMPOSITION, an EHR_STATUS or a FOLDER.");
                break;
        }

        return (VersionedObjectKind.Composition, null, VersionKindSource.Content);
    }

    // The uid is rebuilt into a private, canonical copy (see CanonicalVersionUid), so later changes to the caller's object
    // cannot affect the plan and the store's ordinal comparison does not depend on how the caller spelled the object id.
    // target is the object the uid names whenever its object id is a UUID, even when the uid is not a valid predecessor
    // (a branch version), so that a contribution still detects two versions of one object.
    private static PrecedingVersion? ReadPreceding(ObjectVersionId uid, List<string> errors, out Guid? target)
    {
        ArgumentNullException.ThrowIfNull(uid);
        target = null;
        if (!ObjectVersionId.TryParse(uid.Value, out ObjectVersionId? parsed))
        {
            errors.Add("preceding_version_uid is not a valid OBJECT_VERSION_ID.");
            return null;
        }

        bool namesObject = UuidText.TryParse(parsed.ObjectIdPart, out Guid objectUid);
        target = namesObject ? objectUid : null;
        if (parsed.IsBranch)
        {
            errors.Add("preceding_version_uid is a branch version; only trunk versions exist.");
            return null;
        }

        if (!namesObject)
        {
            errors.Add("preceding_version_uid does not name a versioned object of this server (its object id is not a UUID).");
            return null;
        }

        return PrecedingVersion.Of(objectUid, parsed);
    }

    // Request errors (including the audit's) and content errors stay apart; see VersionPlanning.ToResult for how a
    // single version turns them into a problem. targetUid is the object the request names, reported even on failure.
    private static VersionPlanning Combine(
        Guid? targetUid,
        List<string> errors,
        List<string> contentErrors,
        VersionOperation operation,
        AuditInput audit,
        Func<VersionAudit, VersionPlan> create) =>
        Combine(targetUid, errors, contentErrors, CommitAudits.ForVersion(operation, audit), create);

    // As above, with the audit already resolved (a captured version's).
    private static VersionPlanning Combine(
        Guid? targetUid,
        List<string> errors,
        List<string> contentErrors,
        OpenEhrResult<VersionAudit> resolved,
        Func<VersionAudit, VersionPlan> create)
    {
        if (!resolved.IsSuccess)
        {
            // CommitAudits reports only invalid input.
            errors.AddRange(((OpenEhrProblem.Invalid)resolved.Problem).Errors);
        }

        return errors.Count > 0 || contentErrors.Count > 0
            ? VersionPlanning.Failed(targetUid, errors, contentErrors)
            : VersionPlanning.Planned(create(resolved.Value));
    }

    // The resolved audit of a version captured for operation; another operation is a programmer error.
    private static OpenEhrResult<VersionAudit> AuditFor(VersionDescriptor version, VersionOperation operation)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Operation.IsSuccess && version.Operation.Value == operation && version.Audit is { } audit
            ? audit
            : throw new ArgumentException("The version was captured for another operation.", nameof(version));
    }
}