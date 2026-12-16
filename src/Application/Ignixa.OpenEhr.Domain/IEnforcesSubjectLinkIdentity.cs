// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Declares that a unit of work enforces <see cref="ContributionWrite.ExpectedSubjectLink"/> as its remarks require, on top
/// of the preconditions <see cref="IEnforcesCommitPreconditions"/> declares: the whole stated link (namespace, id, scheme
/// and party type) is compared with the link in effect before the contribution, in the same lock or transaction that
/// applies it, and a difference in any part returns <see cref="CommitResult.SubjectLinkMismatch"/> with nothing applied. A
/// store declares it once it subscribes to the DataLayer test support's <c>SubjectLinkIdentityPreconditionContractTests</c>
/// suite, which checks the declaration too; a store that does not declare it must never be given that precondition.
/// </summary>
/// <remarks>
/// A store that declares only <see cref="IEnforcesCommitPreconditions"/> compares the subject key alone, so an EHR_STATUS
/// change of the link's scheme or party type under the same key, between the writer's check and its write, would pass.
/// The application therefore states the whole link only to a unit of work that declares this capability, and refuses the
/// operations that rely on it otherwise (FHIR <c>$commit</c> and the FHIR sync job answer 501). A wrapper (a decorator)
/// declares it only when the unit of work it delegates to does. Like <see cref="IEnforcesCommitPreconditions"/>, it is a
/// declaration about a unit of work, not a storage port, so it is not in the <c>Ignixa.OpenEhr.Domain.Storage</c>
/// namespace, whose interfaces every storage provider registers.
/// </remarks>
public interface IEnforcesSubjectLinkIdentity : IEnforcesCommitPreconditions;
