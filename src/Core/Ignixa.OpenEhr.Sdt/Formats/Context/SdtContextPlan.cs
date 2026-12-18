// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// The resolved context of one staged document (design section 5), handed to the materializer. It says, for each
/// staged object, which empty slots take which values (<see cref="DefaultsFor"/>); which defaults every locatable the
/// materializer creates beyond the staged ones takes (<see cref="CreatedLocatableDefaults"/>); how explicit fields
/// read in context (<see cref="Language"/>, <see cref="References"/>, <see cref="ComposerSelf"/>); and the warnings.
/// Explicit fields always win: no default targets a slot the document assigns. An event context is created exactly
/// when the root's defaults reach through <c>context</c>. Call-local; immutable except for which reference defaults the
/// operation's references have taken (<see cref="References"/>).
/// </summary>
internal sealed class SdtContextPlan
{
    private readonly FrozenDictionary<SdtStagedObject, ImmutableArray<SdtContextDefault>> _byObject;

    public SdtContextPlan(
        string language,
        bool composerSelf,
        SdtReferenceDefaults references,
        SdtTerminologyIndex terminology,
        ImmutableArray<SdtContextTarget> targets,
        ImmutableArray<SdtContextDefault> createdLocatableDefaults,
        ImmutableArray<SdtIssue> warnings)
    {
        Language = language;
        ComposerSelf = composerSelf;
        References = references;
        Terminology = terminology;
        Targets = targets;
        CreatedLocatableDefaults = createdLocatableDefaults;
        Warnings = warnings;
        // A staged object has reference identity (it does not override equality).
        _byObject = targets.ToFrozenDictionary(target => target.Object, target => target.Defaults);
    }

    /// <summary>Gets the composition's language code (explicit, else <c>ctx/language</c>): the language labels and term rows are read in.</summary>
    public string Language { get; }

    /// <summary>
    /// Gets a value indicating whether <c>ctx/composer_self</c> declares the composer a <c>PARTY_SELF</c>; explicit composer
    /// fields are then read with a slot whose <see cref="SdtValueSlot.IsPartySelf"/> is set.
    /// </summary>
    public bool ComposerSelf { get; }

    /// <summary>
    /// Gets the reference defaults (<c>ctx/id_namespace</c>, <c>ctx/id_scheme</c>) explicit references are read with; a
    /// reference that fills a part takes it (see <see cref="UnusedReferenceWarnings"/>).
    /// </summary>
    public SdtReferenceDefaults References { get; }

    /// <summary>
    /// Gets the operation's index of the caller's terminology rows, built at most once: every later scope of the
    /// operation must be given it (<see cref="SdtValueScope.Terminology"/>) rather than index the rows again.
    /// </summary>
    public SdtTerminologyIndex Terminology { get; }

    /// <summary>Gets the staged objects that take defaults, in document order.</summary>
    public ImmutableArray<SdtContextTarget> Targets { get; }

    /// <summary>Gets the defaults of a locatable the materializer creates that no field stages (a required hidden level): the context links.</summary>
    public ImmutableArray<SdtContextDefault> CreatedLocatableDefaults { get; }

    /// <summary>
    /// Gets the warnings, coalesced by code and target class, in document order: at most
    /// <see cref="SdtFormatOptions.MaxIssues"/> − 1, as one more refuses the operation with <c>diagnostic-limit</c>.
    /// </summary>
    public ImmutableArray<SdtIssue> Warnings { get; }

    /// <summary>Returns the defaults of <paramref name="target"/>; empty when it takes none.</summary>
    public ImmutableArray<SdtContextDefault> DefaultsFor(SdtStagedObject target) => _byObject.GetValueOrDefault(target, []);

    /// <summary>
    /// Returns a <c>context-unused</c> warning for each of <c>ctx/id_namespace</c> and <c>ctx/id_scheme</c> that no
    /// reference has taken, in visit order. Explicit references are read after resolution, so these are not among
    /// <see cref="Warnings"/>: the materializer calls this once every explicit field has been read with
    /// <see cref="References"/>, and appends the result within the same issue budget.
    /// </summary>
    public ImmutableArray<SdtIssue> UnusedReferenceWarnings() =>
        [.. References.Untaken().Select(ordinal => new SdtIssue(SdtIssueCodes.RootPath, SdtIssueCodes.ContextUnused, SdtIssueCodes.ContextUnusedMessage, SdtIssueSeverity.Warning, FieldOrdinal: ordinal))];
}
