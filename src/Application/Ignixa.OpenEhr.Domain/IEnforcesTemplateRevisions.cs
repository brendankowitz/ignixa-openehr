// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Declares that a unit of work enforces <see cref="ContributionWrite.ExpectedTemplates"/> as its remarks require: each
/// stated template's stored text still has the stated revision, checked in the same lock or transaction that applies the
/// contribution, last among the preconditions, and a difference (or a template no longer there) returns
/// <see cref="CommitResult.TemplateChanged"/> with nothing applied. A store declares it once it subscribes to the DataLayer
/// test support's <c>TemplateRevisionPreconditionContractTests</c> suite, which checks the declaration too; a store that
/// does not declare it must never be given that precondition.
/// </summary>
/// <remarks>
/// <para>
/// The application states the precondition only to a unit of work that declares this capability, and replaces or deletes
/// templates (<see cref="ITemplateLifecycle"/>) only when the unit of work declares it: without it, a composition validated
/// against a template's old text could be committed after the template was replaced, or after it was deleted. A wrapper (a
/// decorator) declares it only when the unit of work it delegates to does. Like <see cref="IEnforcesCommitPreconditions"/>,
/// it is a declaration about a unit of work, not a storage port, so it is not in the <c>Ignixa.OpenEhr.Domain.Storage</c>
/// namespace, whose interfaces every storage provider registers.
/// </para>
/// <para>
/// The commit and the template lifecycle must be serialised per tenant and template id: the in-memory store does it with
/// its tenant lock. For a SQL store, a transaction under ordinary isolation is not enough (a commit reading the template's
/// text under read committed, or snapshot isolation, does not stop a concurrent replacement committing between that read and
/// the composition's insert, and the replacement's referenced check does not see the uncommitted composition). Both paths
/// must take one lock per tenant and template id for the length of their transaction (for example
/// <c>sp_getapplock</c> on a resource naming the tenant and the template id, exclusive, owned by the transaction), the
/// commit taking the locks of every template its contribution states in ordinal order of template id, so two commits never
/// wait on each other in opposite orders.
/// </para>
/// <para>
/// The revision compared is taken once, when the template is stored (added or replaced), and kept with it: a store reads
/// the stored revision under its lock or transaction rather than encoding and hashing the OPT text (which can be large) on
/// every commit. The in-memory store keeps it beside the record, published with it; a SQL store keeps it in a column
/// written in the same statement as the text.
/// </para>
/// </remarks>
public interface IEnforcesTemplateRevisions : IOpenEhrUnitOfWork;
