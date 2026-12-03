// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// A model as one context sees it: the model file with that context's extensions merged in, in the order the
/// context lists them. The model document itself is never changed; a model no extension of the context
/// applies to is shared between contexts as-is. Immutable.
/// </summary>
public sealed class EffectiveModel
{
    internal EffectiveModel(ModelDocument model, IReadOnlyList<string> appliedExtensions, IReadOnlyList<Mapping> mappings)
    {
        Base = model;
        AppliedExtensions = ModelList.Snapshot(appliedExtensions);
        Mappings = ModelList.Snapshot(mappings);
    }

    /// <summary>Gets the model name (<c>metadata.name</c>), as used by <c>archetypes</c> and <c>slotArchetype</c>.</summary>
    public string Name => Base.Metadata.Name;

    /// <summary>Gets the model file the mappings start from.</summary>
    public ModelDocument Base { get; }

    /// <summary>Gets the names of the extensions merged in, in the order they were applied; empty when none.</summary>
    public IReadOnlyList<string> AppliedExtensions { get; }

    /// <summary>Gets the <c>spec</c> header of the model file (an extension's header never replaces it).</summary>
    public MappingSpec Spec => Base.Spec;

    /// <summary>Gets the <c>preprocessor</c> of the model file (extensions cannot carry one).</summary>
    public Preprocessor? Preprocessor => Base.Preprocessor;

    /// <summary>
    /// Gets the merged top-level mappings. Each mapping keeps the <see cref="Mapping.Location"/> of the file that
    /// contributed it; mappings contributed by an extension carry no extension method or <c>appendTo</c>.
    /// </summary>
    public IReadOnlyList<Mapping> Mappings { get; }
}
