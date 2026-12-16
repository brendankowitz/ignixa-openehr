// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Declares that a unit of work enforces the two optional commit preconditions, <see cref="ContributionWrite.ExpectedSubject"/>
/// and <see cref="IngestionWrite.ExpectedAssociation"/>, as their remarks require: each is checked in the same lock or
/// transaction that applies the contribution, and a mismatch returns <see cref="CommitResult.SubjectLinkMismatch"/> or
/// <see cref="CommitResult.AssociationConflict"/> with nothing applied. A store declares it once it subscribes to the
/// DataLayer test support's <c>SubjectLinkPreconditionContractTests</c> and <c>IngestionAssociationClaimContractTests</c>
/// suites, which check the declaration too; a store that does not declare it must never be given either precondition.
/// </summary>
/// <remarks>
/// The application states these preconditions only to a unit of work that declares this capability, and refuses the
/// operations that rely on them otherwise (FHIR <c>$commit</c> answers 501) rather than commit through a store that would
/// ignore them: a commit would then file a composition under whichever subject a concurrent relink left its EHR with, and
/// two concurrent first writers of one source resource would both commit. A wrapper (a decorator) declares it only when
/// the unit of work it delegates to does. It is a declaration about a unit of work, not a storage port, so it is not in
/// the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers. The subject
/// precondition this declares compares the subject key alone; <see cref="IEnforcesSubjectLinkIdentity"/> is the stricter
/// declaration that the whole link (<see cref="ContributionWrite.ExpectedSubjectLink"/>: key, scheme and party type) is
/// compared, which FHIR <c>$commit</c> and the FHIR sync job require (C-DOMAIN@2).
/// </remarks>
public interface IEnforcesCommitPreconditions : IOpenEhrUnitOfWork;
