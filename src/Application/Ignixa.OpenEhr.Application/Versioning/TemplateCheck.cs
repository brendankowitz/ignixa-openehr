// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>What <see cref="TemplateGate.CheckAsync"/> found for one command's plans.</summary>
/// <param name="Findings">The content errors, in plan order; empty when every COMPOSITION conforms.</param>
/// <param name="Revisions">
/// The revision of each distinct template the check looked up and the tenant has, by template id (ordinal): the revisions of
/// the texts the COMPOSITIONs were validated against, which the committer states to the store
/// (<see cref="Domain.Storage.ContributionWrite.ExpectedTemplates"/>).
/// </param>
internal sealed record TemplateCheck(IReadOnlyList<string> Findings, IReadOnlyDictionary<string, TemplateRevision> Revisions);
