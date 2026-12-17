// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Applies the template-level default values (design C.3) to the value nodes whose name-free path
/// (<see cref="WebTemplatePath.NameFree"/>) equals the default's <see cref="WebTemplateDefaultValues.CanonicalPath"/> and whose RM type is the
/// default's. Each default is mapped (its XML parsed and charged) once, on the first such node; every further node,
/// such as the same object under another name, reuses the mapping. Every node on a default's path examines it, so
/// each such examination is charged one work unit, whether or not the default maps. A default that reaches no such node is reported as
/// <c>unrepresented-constraint</c> at its path. Indexing the defaults by path is charged when the presets are created.
/// </summary>
internal sealed class WebTemplateDefaultPresets
{
    private readonly WebTemplateGenerationContext _context;
    private readonly Dictionary<string, List<TemplateDefaultValue>> _byPath = new(StringComparer.Ordinal);

    // Every default with its canonical path (null past the path limit, as it matches no node), in template order, so
    // reporting does not build the path again.
    private readonly List<(TemplateDefaultValue Value, string? Path)> _paths = [];

    // The mapping of every default some node took (null when it could not be mapped). A matching node has the default's
    // own RM type, the only one Map accepts, so the default alone identifies its mapping.
    private readonly Dictionary<TemplateDefaultValue, WebTemplateDefaultMapping?> _mappings = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Indexes the template's defaults by canonical path, charging each one unit plus one per character of its
    /// differential path and RM attribute name (the text its path is built from and hashed) before building it.
    /// </summary>
    public WebTemplateDefaultPresets(WebTemplateGenerationContext context)
    {
        _context = context;
        foreach (var value in context.Template.DefaultValues)
        {
            context.ChargeWork(IndexingWork(value), string.Empty);
            var path = WebTemplateDefaultValues.CanonicalPath(value);
            if (path is not null)
            {
                if (!_byPath.TryGetValue(path, out var values))
                {
                    _byPath[path] = values = [];
                }

                values.Add(value);
            }

            _paths.Add((value, path));
        }
    }

    /// <summary>Returns <paramref name="inputs"/> with the defaults for a value node of <paramref name="rmType"/> at <paramref name="path"/> preset.</summary>
    public IReadOnlyList<WebTemplateInput> Apply(IReadOnlyList<WebTemplateInput> inputs, string rmType, WebTemplatePath path)
    {
        if (_byPath.Count == 0 || !_byPath.TryGetValue(path.NameFree, out var values))
        {
            return inputs;
        }

        // Every default at the path is examined at every node, whether or not it maps: charge for each examination
        // before the scan, so the cost of names x defaults shows in the work counter.
        _context.ChargeWork(values.Count, path.Text);
        foreach (var value in values.Where(value => value.RmTypeName == rmType))
        {
            if (!_mappings.TryGetValue(value, out var mapping))
            {
                _mappings[value] = mapping = WebTemplateDefaultValues.Map(value, rmType, _context, path.Text);
            }

            inputs = WebTemplateDefaultValues.Preset(inputs, mapping, _context, path.Text);
        }

        return inputs;
    }

    /// <summary>Reports every default no value node took, at its canonical path (clipped as an issue keeps it when past the path limit).</summary>
    public void ReportUnapplied()
    {
        foreach (var (value, path) in _paths.Where(entry => !_mappings.ContainsKey(entry.Value)))
        {
            _context.Warn(path ?? WebTemplateDefaultValues.CanonicalLocation(value), WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }
    }

    private static int IndexingWork(TemplateDefaultValue value) =>
        (int)Math.Min(1L + value.DifferentialPath.Length + value.RmAttributeName.Length, int.MaxValue);
}
