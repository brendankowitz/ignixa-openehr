// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Applies the template-level default values (design C.3) to the value nodes whose name-free path
/// (<see cref="WebTemplatePath.NameFree"/>) equals the default's <see cref="WebTemplateDefaultValues.CanonicalPath"/> and whose RM type is the
/// default's. A default that reaches no such node is reported as <c>unrepresented-constraint</c> at its path.
/// </summary>
internal sealed class WebTemplateDefaultPresets
{
    private readonly WebTemplateGenerationContext _context;
    private readonly Dictionary<string, List<TemplateDefaultValue>> _byPath = new(StringComparer.Ordinal);
    private readonly HashSet<TemplateDefaultValue> _applied = new(ReferenceEqualityComparer.Instance);

    public WebTemplateDefaultPresets(WebTemplateGenerationContext context)
    {
        _context = context;
        foreach (var value in context.Template.DefaultValues)
        {
            var path = WebTemplateDefaultValues.CanonicalPath(value);
            if (!_byPath.TryGetValue(path, out var values))
            {
                _byPath[path] = values = [];
            }

            values.Add(value);
        }
    }

    /// <summary>Returns <paramref name="inputs"/> with the defaults for a value node of <paramref name="rmType"/> at <paramref name="path"/> preset.</summary>
    public IReadOnlyList<WebTemplateInput> Apply(IReadOnlyList<WebTemplateInput> inputs, string rmType, WebTemplatePath path)
    {
        if (_byPath.Count == 0 || !_byPath.TryGetValue(path.NameFree, out var values))
        {
            return inputs;
        }

        foreach (var value in values.Where(value => value.RmTypeName == rmType))
        {
            inputs = WebTemplateDefaultValues.Preset(inputs, value, rmType, _context, path.Text);
            _applied.Add(value);
        }

        return inputs;
    }

    /// <summary>Reports every default no value node took, at its canonical path.</summary>
    public void ReportUnapplied()
    {
        foreach (var value in _context.Template.DefaultValues.Where(value => !_applied.Contains(value)))
        {
            _context.Warn(
                WebTemplateDefaultValues.CanonicalPath(value), WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }
    }
}
