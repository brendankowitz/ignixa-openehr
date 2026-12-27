// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Reads the constrained attributes of one value constraint (such as a <c>DV_COUNT</c>'s <c>magnitude</c>) for its
/// inputs, and reports every constraint the inputs cannot express as <c>unrepresented-constraint</c>, so nothing is
/// dropped silently. Reading an attribute costs one work unit; <see cref="ReportUnread"/> costs one per attribute and one
/// per whole KiB of its name.
/// </summary>
internal sealed class WebTemplateValueConstraint
{
    private readonly CObject? _constraint;
    private readonly string _path;
    private readonly WebTemplateGenerationContext _context;
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);

    /// <param name="constraint">The value constraint, or <see langword="null"/> when the value is unconstrained.</param>
    /// <param name="path">The value node's path; charges are refused there and warnings are reported below it.</param>
    /// <param name="context">The generation context.</param>
    public WebTemplateValueConstraint(CObject? constraint, string path, WebTemplateGenerationContext context)
    {
        _constraint = constraint;
        _path = path;
        _context = context;
    }

    /// <summary>
    /// Returns the object constraining <paramref name="attribute"/>, or <see langword="null"/>, for one work unit charged
    /// before the attributes are scanned. Only the first is used: further alternatives are reported as unrepresented.
    /// </summary>
    public CObject? Child(string attribute)
    {
        _read.Add(attribute);
        if (_constraint is null)
        {
            return null;
        }

        _context.ChargeWork(1, _path);
        var objects = _constraint.FindAttributes(attribute).SelectMany(constrained => constrained.Children).Take(2).ToArray();
        if (objects.Length == 0)
        {
            return null;
        }

        if (objects.Length > 1)
        {
            Unrepresented(attribute);
        }

        return objects[0];
    }

    /// <summary>
    /// Returns the primitive constraint on <paramref name="attribute"/>, or <see langword="null"/>; a constraint of another
    /// kind is reported as unrepresented.
    /// </summary>
    public T? Primitive<T>(string attribute)
        where T : CPrimitive
    {
        switch (Child(attribute))
        {
            case null:
                return null;
            case CPrimitiveObject { Item: T item }:
                return item;
            default:
                Unrepresented(attribute);
                return null;
        }
    }

    /// <summary>Reports a constraint on <paramref name="attribute"/> that the inputs do not express.</summary>
    public void Unrepresented(string attribute) =>
        _context.Warn(WebTemplatePaths.Location(_path, attribute), WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);

    /// <summary>
    /// Reports every constrained attribute that was not read, once per attribute name: one unit per attribute, and one
    /// more per whole KiB of its name, which is hashed to tell a repeat, charged before it is.
    /// </summary>
    public void ReportUnread()
    {
        foreach (var attribute in _constraint?.Children ?? [])
        {
            _context.ChargeWork(1 + (attribute.RmAttributeName.Length / 1024), _path);
            if (_read.Add(attribute.RmAttributeName))
            {
                Unrepresented(attribute.RmAttributeName);
            }
        }
    }
}
