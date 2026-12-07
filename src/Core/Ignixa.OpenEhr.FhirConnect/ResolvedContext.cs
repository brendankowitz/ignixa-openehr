// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// A context whose every reference resolved: its models (with its extensions merged), its start model and its
/// sub-contexts. Only contexts that passed every load rule exist, so every <c>slotArchetype</c> in
/// <see cref="Models"/> names one of <see cref="Models"/> and every <c>slotContext</c> names one of
/// <see cref="SubContexts"/>. Immutable.
/// </summary>
public sealed class ResolvedContext
{
    internal ResolvedContext(
        ContextDocument document,
        IReadOnlyDictionary<string, EffectiveModel> models,
        IReadOnlyDictionary<string, ResolvedContext> subContexts,
        SourceFile file)
    {
        Document = document;
        Models = models;
        SubContexts = subContexts;
        Start = models[document.Start];
        File = file;
    }

    /// <summary>Gets the context name (<c>metadata.name</c>).</summary>
    public string Name => Document.Metadata.Name;

    /// <summary>Gets the context file.</summary>
    public ContextDocument Document { get; }

    /// <summary>Gets every model listed in <c>archetypes</c>, by name, with this context's extensions applied.</summary>
    public IReadOnlyDictionary<string, EffectiveModel> Models { get; }

    /// <summary>Gets the model mapping starts from (<c>start</c>).</summary>
    public EffectiveModel Start { get; }

    /// <summary>Gets the contexts listed in <c>contexts</c>, by name, each resolved with its own extensions.</summary>
    public IReadOnlyDictionary<string, ResolvedContext> SubContexts { get; }

    /// <summary>The context file, for positioning issues about this context after loading.</summary>
    internal SourceFile File { get; }

    /// <summary>Resolves a <c>slotArchetype</c> name to the effective model of this context.</summary>
    /// <returns>False when the model is not listed in this context.</returns>
    public bool TryResolveSlotArchetype(string name, [NotNullWhen(true)] out EffectiveModel? model)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Models.TryGetValue(name, out model);
    }

    /// <summary>Resolves a <c>slotContext</c> name to a sub-context of this context.</summary>
    /// <returns>False when the context is not listed in this context's <c>contexts</c>.</returns>
    public bool TryResolveSlotContext(string name, [NotNullWhen(true)] out ResolvedContext? context)
    {
        ArgumentNullException.ThrowIfNull(name);
        return SubContexts.TryGetValue(name, out context);
    }
}
