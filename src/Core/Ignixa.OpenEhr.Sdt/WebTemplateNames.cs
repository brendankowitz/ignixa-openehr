// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Identifies constraint objects for the web template (design C.4, C.5): path predicate, names from explicit name
/// constraints or from terms, localized names and descriptions, and term bindings.
/// </summary>
internal sealed class WebTemplateNames(WebTemplateGenerationContext context, WebTemplateReferences references)
{
    private const string NameAttribute = "name";
    private const string Local = "local";
    private const string CommentAnnotation = "comment";

    private readonly Dictionary<CArchetypeRoot, ILookup<string, TermBinding>> _bindings = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The template root is named after the template id, as in the Simplified Formats 4.1 example; its descriptions and
    /// bindings are its archetype's. An explicit name constraint on the root is not represented.
    /// </summary>
    public WebTemplateIdentity Root(TemplateNode root)
    {
        const string path = "";
        var templateId = context.Template.TemplateId;
        if (root.Effective.FindAttributes(NameAttribute).Count > 0)
        {
            context.Warn("/" + NameAttribute, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
        }

        var code = ((CArchetypeRoot)root.UseSite).NodeId;
        var term = code is null ? null : context.Localize(root.Archetype, code, path);
        var name = new WebTemplateName(templateId, new[] { context.Entry(context.DefaultLanguage, templateId, path) }.ToReadOnlyMap());
        return new WebTemplateIdentity(root.NodeId, root.NodeId ?? string.Empty, [name])
        {
            Descriptions = term?.Descriptions ?? WebTemplateCollections.EmptyMap<string>(),
            Annotations = Annotations(term, path),
            TermBindings = code is null ? WebTemplateCollections.EmptyMap<WebTemplateTermBinding>() : Bindings(root.Archetype, code, path),
        };
    }

    /// <summary>Identifies <paramref name="node"/>, reached through <paramref name="attribute"/> of the node at <paramref name="parentPath"/>.</summary>
    /// <remarks>
    /// A named node's identity path (parent path, attribute and predicate) is staged with <see cref="WebTemplatePaths.Prefix"/>,
    /// so one past <see cref="Ignixa.OpenEhr.Paths.ArchetypePath.MaxLength"/> is refused with <c>path-limit</c> here, before
    /// it is built or any term of the node is looked up.
    /// </remarks>
    /// <param name="node">The constraint object.</param>
    /// <param name="parentPath">The parent's path.</param>
    /// <param name="attribute">The RM attribute name.</param>
    /// <param name="collapses">Whether the node is a level that collapses, which has no name of its own.</param>
    public WebTemplateIdentity Identify(TemplateNode node, string parentPath, string attribute, bool collapses)
    {
        if (!WebTemplateRmTypes.IsLocatable(node.Effective.RmTypeName))
        {
            return WebTemplateIdentity.Unnamed(null);
        }

        var predicate = node.NodeId;
        if (collapses)
        {
            return WebTemplateIdentity.Unnamed(predicate);
        }

        var path = WebTemplatePaths.Prefix(parentPath, attribute, predicate);
        var code = node.UseSite is CArchetypeRoot root ? root.NodeId : node.NodeId;
        var term = code is null ? null : context.Localize(node.Archetype, code, path);
        var names = Explicit(node, path) ?? [Default(term, code ?? attribute, path)];
        return new WebTemplateIdentity(predicate, predicate ?? string.Empty, names)
        {
            Descriptions = term?.Descriptions ?? WebTemplateCollections.EmptyMap<string>(),
            Annotations = Annotations(term, path),
            TermBindings = code is null ? WebTemplateCollections.EmptyMap<WebTemplateTermBinding>() : Bindings(node.Archetype, code, path),
        };
    }

    /// <summary>The work of hashing <paramref name="key"/> beyond the unit its operation already costs: one unit per whole KiB.</summary>
    private static int KeyWork(string key) => key.Length / 1024;

    /// <summary>
    /// Returns the text of a binding's value, its length charged before it is built: the code string itself when it is
    /// already a bracketed <c>[terminology::code]</c>, else <c>[terminology::code]</c> written from the code phrase.
    /// </summary>
    private string BindingValue(CodePhrase value, string path)
    {
        if (value.CodeString is ['[', .., ']'] bracketed && bracketed.Contains("::", StringComparison.Ordinal))
        {
            return context.ChargeText(bracketed, path);
        }

        context.ChargeTextLength(value.TerminologyId.Length + value.CodeString.Length + "[::]".Length, path);
        return $"[{value.TerminologyId}::{value.CodeString}]";
    }

    private WebTemplateName Default(WebTemplateLocalizedTerm? term, string fallback, string path)
    {
        if (term?.Text is { } text)
        {
            return new WebTemplateName(text, term.Texts);
        }

        context.Warn(path, WebTemplateIssueCodes.MissingTerm, WebTemplateIssueCodes.MissingTermMessage);
        return new WebTemplateName(fallback, term?.Texts ?? WebTemplateCollections.EmptyMap<string>());
    }

    /// <summary>
    /// Returns the annotations of a node named from <paramref name="term"/>, charged as text: its default-language comment
    /// (Simplified Formats 4.1 example). Other term items are not annotations, and the OPT's own annotations are not read.
    /// </summary>
    private WebTemplateOrderedMap<string> Annotations(WebTemplateLocalizedTerm? term, string path) =>
        term?.Comment is { } comment
            ? new[] { new KeyValuePair<string, string>(context.ChargeText(CommentAnnotation, path), context.ChargeText(comment, path)) }.ToReadOnlyMap()
            : WebTemplateCollections.EmptyMap<string>();

    /// <summary>
    /// Returns the names an explicit name constraint allows (a <c>DV_TEXT</c> name with a string list, or a
    /// <c>DV_CODED_TEXT</c> name with local codes), distinct and in template order, one work unit each; or
    /// <see langword="null"/> when none is listed. A name constraint of another form is not represented.
    /// </summary>
    private List<WebTemplateName?>? Explicit(TemplateNode node, string path)
    {
        if (node.Effective.FindAttributes(NameAttribute).Count == 0)
        {
            return null;
        }

        var namePath = WebTemplatePaths.Location(path, NameAttribute);
        var names = new List<WebTemplateName?>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, nameNode) in references.Alternatives(node, NameAttribute, namePath))
        {
            var allowed = nameNode.Effective.RmTypeName switch
            {
                "DV_TEXT" => TextNames(nameNode, namePath),
                "DV_CODED_TEXT" => CodedNames(nameNode, node.Archetype, namePath),
                _ => null,
            };
            if (allowed is null)
            {
                context.Warn(namePath, WebTemplateIssueCodes.UnrepresentedConstraint, WebTemplateIssueCodes.UnrepresentedConstraintMessage);
                continue;
            }

            foreach (var name in allowed.Where(name => seen.Add(name.Text)))
            {
                context.ChargeWork(1, path);
                names.Add(name);
            }
        }

        return names.Count == 0 ? null : names;
    }

    /// <summary>
    /// The listed names of a <c>DV_TEXT</c> name; none for an unconstrained value; <see langword="null"/> for a pattern, an
    /// open list (any other name is allowed too, so the node keeps its term name) or another form.
    /// </summary>
    private IEnumerable<WebTemplateName>? TextNames(TemplateNode name, string path) =>
        name.Effective.FindAttributes("value").SelectMany(attribute => attribute.Children).ToArray() switch
        {
            [] => [],
            [CPrimitiveObject { Item: CString { List.Count: > 0, Pattern: null, ListOpen: not true } text }] =>
                text.List.Select(entry => new WebTemplateName(entry, new[] { context.Entry(context.DefaultLanguage, entry, path) }.ToReadOnlyMap())),
            _ => null,
        };

    /// <summary>The names of a <c>DV_CODED_TEXT</c> name with local codes, from the codes' terms; <see langword="null"/> for another form.</summary>
    private IEnumerable<WebTemplateName>? CodedNames(TemplateNode name, CArchetypeRoot owner, string path) =>
        name.Effective.FindAttributes("defining_code").SelectMany(attribute => attribute.Children).ToArray() switch
        {
            [CCodePhrase { CodeList.Count: > 0, ReferenceSetUri: null, TerminologyId: null or Local } phrase] =>
                phrase.CodeList.Select(code => Default(context.Localize(owner, code, path), code, path)),
            _ => null,
        };

    /// <summary>
    /// Returns the bindings of <paramref name="code"/> in <paramref name="owner"/> by terminology, in document order; a
    /// second binding in one terminology is reported as <c>duplicate-term-binding</c> and left out. Keys are hashed only
    /// after they are charged: indexing the owner's bindings by code costs one unit per binding plus one per KiB of its
    /// code, looking <paramref name="code"/> up one per KiB of it, and reading each binding one unit plus one per KiB of its
    /// terminology.
    /// </summary>
    private WebTemplateOrderedMap<WebTemplateTermBinding> Bindings(CArchetypeRoot owner, string code, string path)
    {
        if (owner.TermBindings.Count == 0)
        {
            return WebTemplateCollections.EmptyMap<WebTemplateTermBinding>();
        }

        if (!_bindings.TryGetValue(owner, out var byCode))
        {
            context.ChargeWork((int)Math.Min(owner.TermBindings.Sum(binding => 1L + KeyWork(binding.Code)), int.MaxValue), path);
            _bindings[owner] = byCode = owner.TermBindings.ToLookup(binding => binding.Code, StringComparer.Ordinal);
        }

        context.ChargeWork(KeyWork(code), path);
        var bindings = new List<KeyValuePair<string, WebTemplateTermBinding>>();
        var terminologies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in byCode[code])
        {
            context.ChargeWork(1 + KeyWork(binding.Terminology), path);
            if (!terminologies.Add(binding.Terminology))
            {
                context.Warn(path, WebTemplateIssueCodes.DuplicateTermBinding, WebTemplateIssueCodes.DuplicateTermBindingMessage);
                continue;
            }

            var value = new WebTemplateTermBinding(BindingValue(binding.Value, path), context.ChargeText(binding.Terminology, path));
            bindings.Add(new(context.ChargeText(binding.Terminology, path), value));
        }

        return bindings.ToReadOnlyMap();
    }
}
