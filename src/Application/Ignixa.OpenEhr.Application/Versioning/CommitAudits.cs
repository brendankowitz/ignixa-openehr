// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The merge rules between a caller's <see cref="AuditInput"/> and the server defaults. A supplied change type or
/// lifecycle state must be coded in the <c>openehr</c> terminology with a code the operation allows, and its rubric is
/// replaced by the canonical one; a supplied committer or description must be of a registered RM type, satisfy the RM
/// and have a canonical JSON form, and the audit keeps its own copy; anything else is <see cref="OpenEhrProblem.Invalid"/>.
/// Errors name the field and the rule (and a path within the field), never the submitted code, rubric, terminology or text.
/// </summary>
internal static class CommitAudits
{
    private static readonly string[] UpdateChangeTypes = [OpenEhrTerms.Amendment, OpenEhrTerms.Modification, OpenEhrTerms.Synthesis];

    private static readonly string[] LiveLifecycleStates = [OpenEhrTerms.Complete, OpenEhrTerms.Incomplete];

    /// <summary>
    /// Resolves the commit audit of one version. Change type: defaults 249 (create), 251 (update), 523 (delete); a
    /// supplied one must be 249 for a create, 250/251/252 for an update and 523 for a delete. Lifecycle state: defaults
    /// 532 (complete) for a create or update and 523 (deleted) for a delete; a create or update may supply 532 or 553, a
    /// delete only 523.
    /// </summary>
    public static OpenEhrResult<VersionAudit> ForVersion(VersionOperation operation, AuditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        List<string> errors = [];
        PartyProxy? committer = ValidatedCopy(input.Committer, "committer", errors);
        DvText? description = ValidatedCopy(input.Description, "description", errors);
        DvCodedText? changeType = ResolveChangeType(operation, input.ChangeType, errors);
        string? lifecycleState = ResolveLifecycleState(operation, input.LifecycleState, errors);
        return errors.Count > 0
            ? new OpenEhrProblem.Invalid(errors)
            : new VersionAudit(new ResolvedAudit(committer, description, changeType!), lifecycleState!);
    }

    /// <summary>
    /// Resolves a contribution's own audit: the change type defaults to 249 and may be any openEHR change type; a
    /// contribution audit has no lifecycle state.
    /// </summary>
    public static OpenEhrResult<ResolvedAudit> ForContribution(AuditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        List<string> errors = [];
        PartyProxy? committer = ValidatedCopy(input.Committer, "committer", errors);
        DvText? description = ValidatedCopy(input.Description, "description", errors);
        DvCodedText? changeType = input.ChangeType is null ? Canonical(OpenEhrTerms.Creation) : null;
        if (input.ChangeType is not null && ReadOpenEhrCode(input.ChangeType, "change_type", errors) is { } code)
        {
            if (OpenEhrTerms.TryGetChangeTypeRubric(code, out _))
            {
                changeType = Canonical(code);
            }
            else
            {
                errors.Add("change_type is not an openEHR audit change type.");
            }
        }

        if (input.LifecycleState is not null)
        {
            errors.Add("A contribution audit has no lifecycle_state; set it on the versions.");
        }

        return errors.Count > 0
            ? new OpenEhrProblem.Invalid(errors)
            : new ResolvedAudit(committer, description, changeType!);
    }

    /// <summary>
    /// Decides what a contribution version does from its required change type: 249 creates, 250/251/252 update and
    /// 523 deletes.
    /// </summary>
    public static OpenEhrResult<VersionOperation> OperationOf(DvCodedText? changeType)
    {
        if (changeType is null)
        {
            return new OpenEhrProblem.Invalid(["commit_audit.change_type is required for a contribution version."]);
        }

        List<string> errors = [];
        string? code = ReadOpenEhrCode(changeType, "change_type", errors);
        if (code is null)
        {
            return new OpenEhrProblem.Invalid(errors);
        }

        return code switch
        {
            OpenEhrTerms.Creation => VersionOperation.Create,
            OpenEhrTerms.Amendment or OpenEhrTerms.Modification or OpenEhrTerms.Synthesis => VersionOperation.Update,
            OpenEhrTerms.Deleted => VersionOperation.Delete,
            _ => new OpenEhrProblem.Invalid(
                ["change_type does not create (249), update (250, 251, 252) or delete (523) a version."]),
        };
    }

    /// <summary>
    /// Returns the audit's own copy of a supplied committer or description once it satisfies the RM (its mandatory
    /// attributes and invariants, see <see cref="RmValidator.Validate"/>), or null (with the reasons in
    /// <paramref name="errors"/>, by field and path) when it is absent or invalid. As for content (see
    /// <see cref="VersionPlan"/>), only the serializer reads the caller's object: one with no canonical JSON form is
    /// reported at the names-and-indices part of its JSON path, since the serializer's reason may quote the value, and
    /// the RM rules are checked on the copy, so the committed audit never shares an object with the caller.
    /// </summary>
    private static T? ValidatedCopy<T>(T? value, string field, List<string> errors)
        where T : class
    {
        if (value is null)
        {
            return null;
        }

        // As for content: an unregistered CLR subtype would make the serializer and the validator throw.
        if (!RmTypeRegistry.TryGetByClrType(value.GetType(), out _))
        {
            errors.Add($"{field}: the value is not of a registered RM type.");
            return null;
        }

        T copy;
        try
        {
            copy = ContentSnapshot.Of(value);
        }
        catch (OpenEhrJsonException ex)
        {
            errors.Add($"{FieldPath(field, ContentSnapshot.SafeJsonPath(ex.JsonPath))}: the value cannot be represented in canonical JSON.");
            return null;
        }

        // As for content: the RM invariants as well as the mandatory attributes; messages never carry the value.
        List<string> invalid = [.. RmValidator.Validate(copy)
            .Select(issue => $"{FieldPath(field, ContentSnapshot.SafeRmPath(issue.Path))}: {issue.Message}")];
        if (invalid.Count > 0)
        {
            errors.AddRange(invalid);
            return null;
        }

        return copy;
    }

    // The field is the validated object's root ("/"), so a safe path within it is appended only below the root.
    private static string FieldPath(string field, string safePath) => safePath == "/" ? field : field + safePath;

    private static DvCodedText? ResolveChangeType(VersionOperation operation, DvCodedText? supplied, List<string> errors)
    {
        if (supplied is null)
        {
            return Canonical(operation switch
            {
                VersionOperation.Create => OpenEhrTerms.Creation,
                VersionOperation.Update => OpenEhrTerms.Modification,
                VersionOperation.Delete => OpenEhrTerms.Deleted,
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown version operation."),
            });
        }

        string? code = ReadOpenEhrCode(supplied, "change_type", errors);
        if (code is null)
        {
            return null;
        }

        bool allowed = operation switch
        {
            VersionOperation.Create => code == OpenEhrTerms.Creation,
            VersionOperation.Update => UpdateChangeTypes.Contains(code),
            VersionOperation.Delete => code == OpenEhrTerms.Deleted,
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown version operation."),
        };
        if (!allowed)
        {
            errors.Add($"change_type contradicts {Describe(operation)}.");
            return null;
        }

        return Canonical(code);
    }

    private static string? ResolveLifecycleState(VersionOperation operation, DvCodedText? supplied, List<string> errors)
    {
        string fallback = operation == VersionOperation.Delete ? OpenEhrTerms.LifecycleDeleted : OpenEhrTerms.Complete;
        if (supplied is null)
        {
            return fallback;
        }

        string? code = ReadOpenEhrCode(supplied, "lifecycle_state", errors);
        if (code is null)
        {
            return null;
        }

        bool allowed = operation == VersionOperation.Delete
            ? code == OpenEhrTerms.LifecycleDeleted
            : LiveLifecycleStates.Contains(code);
        if (!allowed)
        {
            errors.Add(operation == VersionOperation.Delete
                ? "lifecycle_state contradicts a delete; a deleted version is 523 (deleted)."
                : $"lifecycle_state is not allowed for {Describe(operation)}; use 532 (complete) or 553 (incomplete).");
            return null;
        }

        return code;
    }

    private static string? ReadOpenEhrCode(DvCodedText coded, string name, List<string> errors)
    {
        string? terminology = coded.DefiningCode?.TerminologyId?.Value;
        string? code = coded.DefiningCode?.CodeString;
        if (!string.Equals(terminology, OpenEhrTerms.TerminologyId, StringComparison.Ordinal))
        {
            errors.Add($"{name} must be coded in the '{OpenEhrTerms.TerminologyId}' terminology.");
            return null;
        }

        if (string.IsNullOrEmpty(code))
        {
            errors.Add($"{name} has no code.");
            return null;
        }

        return code;
    }

    // Called only with codes already checked to be change types.
    private static DvCodedText Canonical(string changeTypeCode) =>
        OpenEhrTerms.TryGetChangeTypeRubric(changeTypeCode, out string? rubric)
            ? new()
            {
                Value = rubric,
                DefiningCode = new CodePhrase
                {
                    TerminologyId = new TerminologyId { Value = OpenEhrTerms.TerminologyId },
                    CodeString = changeTypeCode,
                },
            }
            : throw new ArgumentOutOfRangeException(nameof(changeTypeCode), changeTypeCode, "Not an openEHR audit change type.");

    private static string Describe(VersionOperation operation) => operation switch
    {
        VersionOperation.Create => "a create",
        VersionOperation.Update => "an update",
        VersionOperation.Delete => "a delete",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown version operation."),
    };
}