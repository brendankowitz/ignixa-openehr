// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>Generates web templates from fixtures and navigates their trees.</summary>
internal static class WebTemplateTrees
{
    public static WebTemplate Generate(string file, WebTemplateOptions? options = null) =>
        WebTemplateGenerator.Generate(OptFixtures.Load(file), options);

    /// <summary>Returns the refusal of generating <paramref name="template"/> with <paramref name="options"/>.</summary>
    public static WebTemplateIssue Refusal(OperationalTemplate template, WebTemplateOptions? options = null) =>
        Should.Throw<WebTemplateGenerationException>(() => WebTemplateGenerator.Generate(template, options)).Issue;

    /// <summary>Returns the node reached from <paramref name="node"/> by following child ids.</summary>
    public static WebTemplateNode At(this WebTemplateNode node, params string[] ids) =>
        ids.Aggregate(node, (current, id) => current.Children.Single(child => child.Id == id));

    public static string[] ChildIds(this WebTemplateNode node) => [.. node.Children.Select(child => child.Id)];

    /// <summary>Returns <paramref name="node"/> and every node below it, depth first.</summary>
    public static IEnumerable<WebTemplateNode> SelfAndDescendants(this WebTemplateNode node) =>
        node.Children.SelectMany(SelfAndDescendants).Prepend(node);

    /// <summary>Returns the single node whose aqlPath is <paramref name="aqlPath"/>.</summary>
    public static WebTemplateNode ByPath(this WebTemplate template, string aqlPath) =>
        template.Tree.SelfAndDescendants().Single(node => node.AqlPath == aqlPath);

    public static string InputsJson(this WebTemplateNode node) => OptFixtures.Json(node.Inputs);

    public static string[] RouteAttributes(this WebTemplateNode node) => [.. node.Route.Select(step => step.Attribute)];

    /// <summary>Returns the warnings as <c>code@path</c> strings.</summary>
    public static string[] Warnings(this WebTemplate template) => [.. template.Issues.Select(issue => issue.Code + "@" + issue.Path)];
}
