// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Builds the inputs of one value constraint located in a template, with a fresh generation context.</summary>
internal sealed class InputProbe
{
    private InputProbe(WebTemplateValueInputs result, WebTemplateGenerationContext context, string path)
    {
        Result = result;
        Context = context;
        Path = path;
    }

    public WebTemplateValueInputs Result { get; }

    public WebTemplateGenerationContext Context { get; }

    /// <summary>Gets the value node's path the inputs were built for.</summary>
    public string Path { get; }

    /// <summary>Gets the inputs as compact web template JSON.</summary>
    public string Json => OptFixtures.Json(Result.Inputs);

    public IReadOnlyList<WebTemplateIssue> Issues => Context.Diagnostics.Issues;

    /// <summary>
    /// Builds the inputs for the constraint at <paramref name="rootPath"/> + <paramref name="valuePath"/>, owned by the
    /// archetype root at <paramref name="rootPath"/>, using the constraint's own RM type unless <paramref name="rmType"/> is given.
    /// Where the attribute has alternatives, <paramref name="alternative"/> picks the one with that RM type.
    /// </summary>
    public static InputProbe Of(
        string file, string rootPath, string valuePath, WebTemplateOptions? options = null, string? rmType = null, string? alternative = null)
    {
        var template = OptFixtures.Load(file);
        var context = OptFixtures.Context(template, options);
        var path = (rootPath == "/" ? string.Empty : rootPath) + valuePath;
        var constraint = alternative is null
            ? OptFixtures.Single(template, path)
            : template.FindByPath(path).Single(candidate => candidate.RmTypeName == alternative);
        return new InputProbe(
            WebTemplateInputBuilder.Build(rmType ?? constraint.RmTypeName, constraint, OptFixtures.Root(template, rootPath), path, context),
            context,
            path);
    }

    /// <summary>Builds the inputs of an unconstrained value of <paramref name="rmType"/>.</summary>
    public static InputProbe Unconstrained(string rmType)
    {
        var template = OptFixtures.Load(OptFixtures.BloodPressure);
        var context = OptFixtures.Context(template);
        return new InputProbe(WebTemplateInputBuilder.Build(rmType, null, template.Definition, "/x", context), context, "/x");
    }

    /// <summary>
    /// Builds the merged coded-text-or-text inputs for the <c>DV_CODED_TEXT</c> constraint at the given path and the
    /// <c>DV_TEXT</c> alternative beside it, when there is one.
    /// </summary>
    public static InputProbe CodedOrText(string file, string rootPath, string valuePath, WebTemplateOptions? options = null)
    {
        var template = OptFixtures.Load(file);
        var context = OptFixtures.Context(template, options);
        var path = (rootPath == "/" ? string.Empty : rootPath) + valuePath;
        var alternatives = template.FindByPath(path).ToArray();
        return new InputProbe(
            WebTemplateInputBuilder.BuildCodedTextOrText(
                alternatives.Single(candidate => candidate.RmTypeName == "DV_CODED_TEXT"),
                alternatives.SingleOrDefault(candidate => candidate.RmTypeName == "DV_TEXT"),
                OptFixtures.Root(template, rootPath),
                path,
                context),
            context,
            path);
    }
}
