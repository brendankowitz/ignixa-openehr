// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// One version a request asks to commit, with its input validated but the store not yet consulted. The factories turn
/// every user-input mistake into <see cref="OpenEhrProblem.Invalid"/>, so that <see cref="ContributionCommitter"/> only
/// ever builds well-formed <c>VersionWrite</c>s. <see cref="Data"/> is the plan's own copy of the caller's content (see
/// <see cref="ContentSnapshot"/>), so the server may complete it without touching the caller's object.
/// </summary>
/// <param name="Operation">What the version does.</param>
/// <param name="Kind">The kind the target must have.</param>
/// <param name="TargetUid">
/// The versioned object to version: null for a create, and for an update of the EHR's own EHR_STATUS through its route
/// (the committer resolves it from the EHR).
/// </param>
/// <param name="PrecedingVersionUid">The version the caller says is the latest; null exactly for a create.</param>
/// <param name="Data">The content; null exactly for a delete.</param>
/// <param name="Subject">For an EHR_STATUS, the subject to link the EHR to; null removes the link.</param>
/// <param name="Audit">The resolved commit audit and lifecycle state.</param>
/// <param name="KindFromRoute">
/// Whether the route asserted <paramref name="Kind"/> (a target of another kind is then "not found"), rather than the
/// content implying it (a target of another kind is then invalid input).
/// </param>
internal sealed partial record VersionPlan(
    VersionOperation Operation,
    VersionedObjectKind Kind,
    Guid? TargetUid,
    ObjectVersionId? PrecedingVersionUid,
    Locatable? Data,
    SubjectKey? Subject,
    VersionAudit Audit,
    bool KindFromRoute)
{
    public static OpenEhrResult<VersionPlan> NewComposition(Composition composition, AuditInput audit)
    {
        List<string> errors = [];
        Composition? data = ValidatedCopy(composition, VersionOperation.Create, errors);
        return Combine(errors, VersionOperation.Create, audit, a => new VersionPlan(
            VersionOperation.Create, VersionedObjectKind.Composition, null, null, data, null, a, KindFromRoute: true));
    }

    public static OpenEhrResult<VersionPlan> NewEhrStatus(EhrStatus status, AuditInput audit)
    {
        List<string> errors = [];
        SubjectKey? subject = EhrStatusRules.Check(status, errors);
        EhrStatus? data = ValidatedCopy(status, VersionOperation.Create, errors);
        return Combine(errors, VersionOperation.Create, audit, a => new VersionPlan(
            VersionOperation.Create, VersionedObjectKind.EhrStatus, null, null, data, subject, a, KindFromRoute: true));
    }

    public static OpenEhrResult<VersionPlan> CompositionUpdate(
        Guid targetUid, ObjectVersionId precedingVersionUid, Composition composition, AuditInput audit)
    {
        ArgumentNullException.ThrowIfNull(composition);
        List<string> errors = [];
        Preceding? preceding = ReadPreceding(precedingVersionUid, errors);
        AddError(errors, CheckDeclaredUid(composition, targetUid));
        Composition? data = ValidatedCopy(composition, VersionOperation.Update, errors);
        return Combine(errors, VersionOperation.Update, audit, a => new VersionPlan(
            VersionOperation.Update, VersionedObjectKind.Composition, targetUid, preceding!.Uid, data, null, a, KindFromRoute: true));
    }

    public static OpenEhrResult<VersionPlan> CompositionDelete(ObjectVersionId precedingVersionUid, AuditInput audit)
    {
        List<string> errors = [];
        Preceding? preceding = ReadPreceding(precedingVersionUid, errors);
        return Combine(errors, VersionOperation.Delete, audit, a => new VersionPlan(
            VersionOperation.Delete, VersionedObjectKind.Composition, preceding!.ObjectUid, preceding.Uid, null, null, a, KindFromRoute: true));
    }

    public static OpenEhrResult<VersionPlan> EhrStatusUpdate(ObjectVersionId precedingVersionUid, EhrStatus status, AuditInput audit)
    {
        List<string> errors = [];
        Preceding? preceding = ReadPreceding(precedingVersionUid, errors);
        SubjectKey? subject = EhrStatusRules.Check(status, errors);
        EhrStatus? data = ValidatedCopy(status, VersionOperation.Update, errors);
        return Combine(errors, VersionOperation.Update, audit, a => new VersionPlan(
            VersionOperation.Update, VersionedObjectKind.EhrStatus, null, preceding!.Uid, data, subject, a, KindFromRoute: true));
    }

    /// <summary>
    /// Plans a contribution version. Its change type decides the operation; the target is the object of its preceding
    /// version; the kind is implied by the content (a delete always targets a composition).
    /// </summary>
    public static OpenEhrResult<VersionPlan> ContributionVersion(ContributionVersionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Audit);
        OpenEhrResult<VersionOperation> operationResult = CommitAudits.OperationOf(input.Audit.ChangeType);
        if (!operationResult.IsSuccess)
        {
            return operationResult.Problem;
        }

        VersionOperation operation = operationResult.Value;
        List<string> errors = [];
        Preceding? preceding = ReadContributionPreceding(operation, input.PrecedingVersionUid, errors);
        if (operation == VersionOperation.Update && preceding is not null && input.Data is Composition or EhrStatus)
        {
            AddError(errors, CheckDeclaredUid(input.Data, preceding.ObjectUid));
        }

        (VersionedObjectKind kind, Locatable? data, SubjectKey? subject) = ReadContributionData(operation, input.Data, errors);
        return Combine(errors, operation, input.Audit, a => new VersionPlan(
            operation, kind, preceding?.ObjectUid, preceding?.Uid, data, subject, a, KindFromRoute: false));
    }

    /// <summary>
    /// ITS-REST: content sent to update a versioned object may carry a uid, but it must name that object, as the object
    /// id of an OBJECT_VERSION_ID or the root of a HIER_OBJECT_ID (UUIDs compare case-insensitively). Returns the error,
    /// or null when the content has no uid or names <paramref name="target"/>. The server replaces the uid either way.
    /// </summary>
    public static string? CheckDeclaredUid(Locatable data, Guid target)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Uid is not { } uid)
        {
            return null;
        }

        string? objectId = uid switch
        {
            ObjectVersionId => ObjectVersionId.TryParse(uid.Value, out ObjectVersionId? version) ? version.ObjectIdPart : null,
            HierObjectId => HierObjectId.TryParse(uid.Value, out HierObjectId? hierId) ? hierId.Root : null,
            _ => null,
        };
        string type = data is EhrStatus ? "EHR_STATUS" : "COMPOSITION";
        return Guid.TryParse(objectId, out Guid named) && named == target
            ? null
            : $"{type}.uid '{uid.Value}' does not name the versioned object '{target:D}' being updated.";
    }

    private static void AddError(List<string> errors, string? error)
    {
        if (error is not null)
        {
            errors.Add(error);
        }
    }

    /// <summary>
    /// Checks <paramref name="content"/> as the server will commit it, without changing the caller's object, and returns
    /// the plan's own copy with the server's values in place; or null, with the reasons in <paramref name="errors"/>.
    /// What the server fills in itself is not reported: a create's uid (always replaced by the new version uid, whatever
    /// the caller sent; LOCATABLE.uid is optional otherwise) and an EHR_STATUS's missing subject (PARTY_SELF). Only
    /// content that passes is copied, since the copy is a JSON round trip that content with, say, a null container
    /// element cannot make; content that passes but still has no canonical JSON form is reported at its JSON path.
    /// </summary>
    private static T? ValidatedCopy<T>(T content, VersionOperation operation, List<string> errors)
        where T : Locatable
    {
        ArgumentNullException.ThrowIfNull(content);
        bool replacesUid = operation == VersionOperation.Create;
        bool defaultsSubject = content is EhrStatus { Subject: null };
        List<string> missing = [.. RmValidator.CheckMandatory(content)
            .Where(issue => !(replacesUid && IsAtOrBelow(issue.Path, "/uid")) && !(defaultsSubject && issue.Path == "/subject"))
            .Select(issue => $"{issue.Path}: {issue.Message}")];
        if (missing.Count > 0)
        {
            errors.AddRange(missing);
            return null;
        }

        T copy;
        try
        {
            copy = ContentSnapshot.Of(content);
        }
        catch (OpenEhrJsonException ex)
        {
            // The serializer's reason may quote the offending value (a number, a string, a key), which can be patient
            // data, so the error names only where the problem is, never what the data is.
            errors.Add($"{SafeJsonPath(ex.JsonPath)}: the content cannot be represented in canonical JSON.");
            return null;
        }

        if (replacesUid)
        {
            copy.Uid = null;
        }

        if (copy is EhrStatus status)
        {
            status.Subject ??= new PartySelf();
        }

        // The check above skips what the server fills in, by path; but the validator visits a shared instance once, at
        // its first path, so an incomplete uid that is also used deeper in the graph is reported only under /uid and
        // skipped. The copy is a tree with the server's values in place, so checking it with nothing skipped catches that.
        List<string> incomplete = [.. RmValidator.CheckMandatory(copy).Select(issue => $"{issue.Path}: {issue.Message}")];
        if (incomplete.Count > 0)
        {
            errors.AddRange(incomplete);
            return null;
        }

        return copy;
    }

    private static bool IsAtOrBelow(string path, string attributePath) =>
        path == attributePath || path.StartsWith(attributePath + "/", StringComparison.Ordinal);

    // A JSON path is built from RM attribute names and list indices, but a Hash entry adds its key (['key']), which is
    // data. Only the leading run of names and indices is reported, so a key never reaches the error.
    private static string SafeJsonPath(string jsonPath)
    {
        Match names = SafeJsonPathPrefix().Match(jsonPath);
        return names.Success ? names.Value : "$";
    }

    [GeneratedRegex(@"^\$(?:\.[A-Za-z_][A-Za-z0-9_]*|\[[0-9]+\])*", RegexOptions.CultureInvariant)]
    private static partial Regex SafeJsonPathPrefix();

    private static Preceding? ReadContributionPreceding(VersionOperation operation, ObjectVersionId? uid, List<string> errors)
    {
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

        return ReadPreceding(uid, errors);
    }

    private static (VersionedObjectKind Kind, Locatable? Data, SubjectKey? Subject) ReadContributionData(
        VersionOperation operation, Locatable? data, List<string> errors)
    {
        switch (operation, data)
        {
            case (VersionOperation.Delete, _):
                return (VersionedObjectKind.Composition, null, null);
            case (_, Composition composition):
                return (VersionedObjectKind.Composition, ValidatedCopy(composition, operation, errors), null);
            case (VersionOperation.Update, EhrStatus status):
                SubjectKey? subject = EhrStatusRules.Check(status, errors);
                return (VersionedObjectKind.EhrStatus, ValidatedCopy(status, operation, errors), subject);
            case (_, EhrStatus):
                errors.Add("An EHR_STATUS is created only with its EHR; a contribution can only update it.");
                break;
            case (_, null):
                errors.Add("data is required to create or update a version.");
                break;
            default:
                errors.Add($"data must be a COMPOSITION or an EHR_STATUS, not a {data.GetType().Name}.");
                break;
        }

        return (VersionedObjectKind.Composition, null, null);
    }

    // The uid is rebuilt into a private, canonical copy (see CanonicalVersionUid), so later changes to the caller's object
    // cannot affect the plan and the store's ordinal comparison does not depend on how the caller cased the object id.
    private static Preceding? ReadPreceding(ObjectVersionId uid, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(uid);
        if (!ObjectVersionId.TryParse(uid.Value, out ObjectVersionId? parsed))
        {
            errors.Add($"The preceding version uid '{uid.Value}' is not a valid OBJECT_VERSION_ID.");
            return null;
        }

        if (parsed.IsBranch)
        {
            errors.Add($"The preceding version uid '{parsed}' is a branch version; only trunk versions exist.");
            return null;
        }

        if (!Guid.TryParse(parsed.ObjectIdPart, out Guid objectUid))
        {
            errors.Add($"The preceding version uid '{parsed}' does not name a versioned object of this server (its object id is not a UUID).");
            return null;
        }

        return new Preceding(CanonicalVersionUid.Of(objectUid, parsed), objectUid);
    }

    private static OpenEhrResult<VersionPlan> Combine(
        List<string> errors, VersionOperation operation, AuditInput audit, Func<VersionAudit, VersionPlan> create)
    {
        OpenEhrResult<VersionAudit> resolved = CommitAudits.ForVersion(operation, audit);
        if (!resolved.IsSuccess)
        {
            // CommitAudits reports only invalid input.
            errors.AddRange(((OpenEhrProblem.Invalid)resolved.Problem).Errors);
        }

        return errors.Count > 0 ? new OpenEhrProblem.Invalid(errors) : create(resolved.Value);
    }

    private sealed record Preceding(ObjectVersionId Uid, Guid ObjectUid);
}