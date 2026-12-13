// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// An element of the source view as FHIRPath sees it: the typed R4 element (<c>ResourceJsonNode.ToElement</c>) with its
/// children indexed once per name, so reading or locating an element never wraps its siblings again. Every call for
/// children is charged to the conversion's <see cref="SourceWork"/> before the evaluator gets them: one step and one
/// per child. That meters what the evaluator does without evaluating an expression node, such as comparing complex
/// operands child by child.
/// </summary>
/// <remarks>Owned by one conversion; not thread-safe. The underlying JSON never changes, so the index stays valid.</remarks>
internal sealed class SourceNode(IElement element, SourceWork work) : IElement
{
    private readonly Dictionary<string, IReadOnlyList<IElement>> _children = new(StringComparer.Ordinal);
    private IReadOnlyList<IElement>? _all;
    private (object? Value, bool Read) _value;

    public string Name => element.Name;

    /// <summary>Gets the typed value, read under the invariant culture whoever asks (see <see cref="CultureNeutral"/>).</summary>
    public object? Value
    {
        get
        {
            if (!_value.Read)
            {
                _value = (CultureNeutral.Run(() => element.Value), true);
            }

            return _value.Value;
        }
    }

    public string InstanceType => element.InstanceType;

    public string Location => element.Location;

    public IType? Type => element.Type;

    public bool HasPrimitiveValue => element.HasPrimitiveValue;

    public IReadOnlyList<IElement> Children(string? name = null)
    {
        IReadOnlyList<IElement>? children;
        if (name is null)
        {
            children = _all ??= Wrap(element.Children(null));
        }
        else if (!_children.TryGetValue(name, out children))
        {
            _children[name] = children = Wrap(element.Children(name));
        }

        work.Charge(1 + children.Count);
        return children;
    }

    public T? Meta<T>()
        where T : class => element.Meta<T>();

    private IReadOnlyList<IElement> Wrap(IReadOnlyList<IElement> children) => children.Count == 0 ? [] : [.. children.Select(child => new SourceNode(child, work))];
}
