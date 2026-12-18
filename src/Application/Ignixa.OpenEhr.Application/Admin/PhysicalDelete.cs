// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// What the two purge handlers share: the fixed texts (none names an id), the request validation of the audit, and the
/// purge with its outcome mapped to a <see cref="PurgeView"/> or an <see cref="OpenEhrProblem"/>.
/// </summary>
internal static class PhysicalDelete
{
    /// <summary>The <see cref="OpenEhrProblem.NotSupported"/> text when the unit of work is not an <see cref="IPhysicalDelete"/>.</summary>
    public const string NoCapability = "This server's storage does not support physical delete.";

    /// <summary>The <see cref="OpenEhrProblem.NotSupported"/> text when the tenant has no purge key.</summary>
    public const string NoPurgeKey = "This server is not configured to tombstone purged data.";

    public const string InvalidActor = "The purge actor is not valid.";

    public const string InvalidReason = "The purge reason is not valid.";

    public const string NoComposition = "The EHR has no composition with this uid.";

    public const string PendingReceipt = "The EHR has FHIR ingestion receipts that have not settled; retry after they do.";

    public const string OverLimit = "The purge exceeds this server's synchronous limit.";

    /// <summary>Adds the audit's request errors to <paramref name="errors"/>: the actor, then the reason.</summary>
    public static void ValidateAudit(List<string> errors, string? actorId, PurgeReason reason)
    {
        if (!PurgeAudit.IsValidActorId(actorId))
        {
            errors.Add(InvalidActor);
        }

        if (!Enum.IsDefined(reason))
        {
            errors.Add(InvalidReason);
        }
    }

    /// <summary>
    /// Purges <paramref name="target"/> within the options' bound and maps the store's answer. A store that finds no purge
    /// key (one withdrawn since the handler's check) changed nothing and is answered as the check would have been,
    /// <see cref="NoPurgeKey"/>; any other exception propagates.
    /// </summary>
    public static async Task<OpenEhrResult<PurgeView>> PurgeAsync(
        IPhysicalDelete store,
        TenantId tenantId,
        PurgeTarget target,
        PurgeAudit audit,
        PhysicalDeleteOptions options,
        CancellationToken cancellationToken)
    {
        PurgeResult result;
        try
        {
            result = await store.PurgeAsync(tenantId, target, audit, options.MaxRowsPerPurge, cancellationToken);
        }
        catch (PurgeKeyUnavailableException)
        {
            return new OpenEhrProblem.NotSupported(NoPurgeKey);
        }

        return result switch
        {
            PurgeResult.Purged purged => PurgeView.Of(purged),
            PurgeResult.AlreadyPurged already => PurgeView.Of(already),
            PurgeResult.EhrNotFound => new OpenEhrProblem.EhrNotFound(target.EhrId),
            PurgeResult.CompositionNotFound => new OpenEhrProblem.NotFound(NoComposition),
            PurgeResult.PendingReceipt => new OpenEhrProblem.AlreadyExists(PendingReceipt),
            PurgeResult.LimitExceeded => new OpenEhrProblem.AlreadyExists(OverLimit),
            _ => throw new InvalidOperationException("The store answered an unknown purge result."),
        };
    }
}
