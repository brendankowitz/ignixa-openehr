// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The merge rules between a caller's <see cref="AuditInput"/> and the server defaults. A supplied change type or
/// lifecycle state must be coded in the <c>openehr</c> terminology with a code the operation allows, and its rubric is
/// replaced by the canonical one; anything else is <see cref="OpenEhrProblem.Invalid"/>.
/// </summary>
internal static class CommitAudits
{
    private static readonly Dictionary<string, string> ChangeTypeRubrics = new(StringComparer.Ordinal)
    {
        [OpenEhrTerms.Creation] = OpenEhrTerms.CreationRubric,
        [OpenEhrTerms.Amendment] = OpenEhrTerms.AmendmentRubric,
        [OpenEhrTerms.Modification] = OpenEhrTerms.ModificationRubric,
        [OpenEhrTerms.Synthesis] = OpenEhrTerms.SynthesisRubric,
        [OpenEhrTerms.Unknown] = OpenEhrTerms.UnknownRubric,
        [OpenEhrTerms.Deleted] = OpenEhrTerms.DeletedRubric,
        [OpenEhrTerms.Attestation] = OpenEhrTerms.AttestationRubric,
    };

    private static readonly string[] UpdateChangeTypes = [OpenEhrTerms.Amendment, OpenEhrTerms.Modification, OpenEhrTerms.Synthesis];

    private static readonly string[] LiveLifecycleStates = [OpenEhrTerms.Complete, OpenEhrTerms.Incomplete];

    /// <summary>
    /// Resolves the commit audit of one version. Change type: defaults 249 (create), 251 (update), 523 (delete); a
    /// supplied one must be 249 for a create, 250/251/252 for an update and 523 for a delete. Lifecycle state: defaults
    /// 532; a create or update may supply 532 or 553, a delete only 523.
    /// </summary>
    public static OpenEhrResult<VersionAudit> ForVersion(VersionOperation operation, AuditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        List<string> errors = [];
        DvCodedText? changeType = ResolveChangeType(operation, input.ChangeType, errors);
        string? lifecycleState = ResolveLifecycleState(operation, input.LifecycleState, errors);
        return errors.Count > 0
            ? new OpenEhrProblem.Invalid(errors)
            : new VersionAudit(new ResolvedAudit(input.Committer, input.Description, changeType!), lifecycleState!);
    }

    /// <summary>
    /// Resolves a contribution's own audit: the change type defaults to 249 and may be any openEHR change type; a
    /// contribution audit has no lifecycle state.
    /// </summary>
    public static OpenEhrResult<ResolvedAudit> ForContribution(AuditInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        List<string> errors = [];
        DvCodedText? changeType = input.ChangeType is null ? Canonical(OpenEhrTerms.Creation) : null;
        if (input.ChangeType is not null && ReadOpenEhrCode(input.ChangeType, "change_type", errors) is { } code)
        {
            if (ChangeTypeRubrics.ContainsKey(code))
            {
                changeType = Canonical(code);
            }
            else
            {
                errors.Add($"change_type {code} is not an openEHR audit change type.");
            }
        }

        if (input.LifecycleState is not null)
        {
            errors.Add("A contribution audit has no lifecycle_state; set it on the versions.");
        }

        return errors.Count > 0
            ? new OpenEhrProblem.Invalid(errors)
            : new ResolvedAudit(input.Committer, input.Description, changeType!);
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
                [$"change_type {code} does not create (249), update (250, 251, 252) or delete (523) a version."]),
        };
    }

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
            errors.Add($"change_type {code} contradicts {Describe(operation)}.");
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
                ? $"lifecycle_state {code} contradicts a delete; a deleted version is 523 (deleted)."
                : $"lifecycle_state {code} is not allowed for {Describe(operation)}; use 532 (complete) or 553 (incomplete).");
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
            errors.Add($"{name} must be coded in the '{OpenEhrTerms.TerminologyId}' terminology, not '{terminology}'.");
            return null;
        }

        if (string.IsNullOrEmpty(code))
        {
            errors.Add($"{name} has no code.");
            return null;
        }

        return code;
    }

    private static DvCodedText Canonical(string changeTypeCode) =>
        new()
        {
            Value = ChangeTypeRubrics[changeTypeCode],
            DefiningCode = new CodePhrase
            {
                TerminologyId = new TerminologyId { Value = OpenEhrTerms.TerminologyId },
                CodeString = changeTypeCode,
            },
        };

    private static string Describe(VersionOperation operation) => operation switch
    {
        VersionOperation.Create => "a create",
        VersionOperation.Update => "an update",
        VersionOperation.Delete => "a delete",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown version operation."),
    };
}