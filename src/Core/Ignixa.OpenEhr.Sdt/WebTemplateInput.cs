// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>One input of a web template node: a field of the node's value that a client fills in.</summary>
public sealed class WebTemplateInput
{
    internal WebTemplateInput(WebTemplateInputType type) => Type = type;

    /// <summary>Gets the name of the value field this input fills (<c>magnitude</c>, <c>unit</c>, <c>code</c>), or <see langword="null"/> for the node's own value.</summary>
    public string? Suffix { get; internal init; }

    /// <summary>Gets the primitive type of the input.</summary>
    public WebTemplateInputType Type { get; }

    /// <summary>Gets the allowed values, or an empty list when any value is allowed.</summary>
    public IReadOnlyList<WebTemplateInputValue> List
    {
        get;
        internal init => field = value.ToReadOnlyList();
    } = WebTemplateCollections.EmptyList<WebTemplateInputValue>();

    /// <summary>Gets a value indicating whether values outside <see cref="List"/> are allowed.</summary>
    public bool ListOpen { get; internal init; }

    /// <summary>Gets the constraints on the input, or <see langword="null"/>.</summary>
    public WebTemplateValidation? Validation { get; internal init; }

    /// <summary>Gets the terminology the values are codes of, or <see langword="null"/>.</summary>
    public string? Terminology { get; internal init; }

    /// <summary>Gets the value the template presets, or <see langword="null"/>.</summary>
    public WebTemplateScalar? DefaultValue { get; internal init; }

    /// <summary>Returns a copy with <see cref="List"/>, <see cref="ListOpen"/> and <see cref="DefaultValue"/> replaced where given.</summary>
    internal WebTemplateInput With(bool? listOpen = null, WebTemplateScalar? defaultValue = null, IReadOnlyList<WebTemplateInputValue>? list = null) =>
        new(Type)
        {
            Suffix = Suffix,
            List = list ?? List,
            ListOpen = listOpen ?? ListOpen,
            Validation = Validation,
            Terminology = Terminology,
            DefaultValue = defaultValue ?? DefaultValue,
        };
}
