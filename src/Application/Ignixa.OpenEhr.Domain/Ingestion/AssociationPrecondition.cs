// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>
/// The association of an ingestion receipt's resource as the writer read it before planning its commit (see
/// <see cref="IngestionWrite.ExpectedAssociation"/>). The commit applies only while the stored association is still
/// exactly <paramref name="Expected"/> (record equality: key, EHR id and versioned object uid); a null
/// <paramref name="Expected"/> means no association may exist. It lets two writers of the same source resource that
/// both planned against the same association (for example both saw none and planned a new versioned object) race
/// safely: exactly one commits and the other learns the association changed, instead of both creating an object.
/// </summary>
/// <param name="Expected">The association the writer read, or null when it read none.</param>
public sealed record AssociationPrecondition(SourceAssociation? Expected)
{
    /// <summary>Gets the precondition that no association exists for the receipt's resource.</summary>
    public static AssociationPrecondition NoneExists { get; } = new(Expected: null);
}
