// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.ObjectModel;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>One allowed value of a web template input list.</summary>
public sealed class WebTemplateInputValue
{
    internal WebTemplateInputValue(string value) => Value = value;

    /// <summary>Gets the value to submit, such as a code.</summary>
    public string Value { get; }

    /// <summary>Gets the label in the default language, or <see langword="null"/> when there is none.</summary>
    public string? Label { get; internal init; }

    /// <summary>Gets the ordinal of an ordinal value, or <see langword="null"/>.</summary>
    public int? Ordinal { get; internal init; }

    /// <summary>Gets the labels per language: the default language first, then the others in ordinal order.</summary>
    public IReadOnlyDictionary<string, string> LocalizedLabels
    {
        get;
        internal init => field = value.ToReadOnlyMap();
    } = WebTemplateCollections.EmptyMap<string>();

    /// <summary>Gets the descriptions per language, ordered like <see cref="LocalizedLabels"/>.</summary>
    public IReadOnlyDictionary<string, string> LocalizedDescriptions
    {
        get;
        internal init => field = value.ToReadOnlyMap();
    } = WebTemplateCollections.EmptyMap<string>();

    /// <summary>
    /// Gets the current state codes a careflow step applies in, each once, in the order first seen in the template; empty
    /// for any other item.
    /// </summary>
    public IReadOnlyList<string> CurrentStates
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<string>();

    /// <summary>Gets the constraints on this value (a unit's range and precision), or <see langword="null"/>.</summary>
    public WebTemplateValidation? Validation { get; internal init; }

    /// <summary>Returns a copy with <see cref="CurrentStates"/> set.</summary>
    internal WebTemplateInputValue WithCurrentStates(IReadOnlyList<string> currentStates) =>
        new(Value)
        {
            Label = Label,
            Ordinal = Ordinal,
            LocalizedLabels = LocalizedLabels,
            LocalizedDescriptions = LocalizedDescriptions,
            CurrentStates = currentStates,
            Validation = Validation,
        };
}
