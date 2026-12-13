// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Creates the graph only after all paths and choices have been checked.</summary>
internal sealed class CompositionMaterializer(OperationalTemplate template, ConstructionContext context, BuildDiagnostics issues)
{
    public void CheckContext()
    {
        Require(context.Composer, "/composer");
        Require(context.Subject, "/subject");
        Require(context.Language, "/language");
        Require(context.Territory, "/territory");
        Require(context.Category, "/category");
        Require(context.StartTime, "/context/start_time");
        Require(context.Setting, "/context/setting");
        if (!string.Equals(context.TemplateId, template.TemplateId, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(context.TemplateId))
        {
            issues.Add(DiagnosticPath.Root.Child("archetype_details/template_id"), "Construction requires the ID of the supplied operational template.");
        }
    }

    public Composition Materialize(PlannedOccurrence root)
    {
        var composition = (Composition)Create(root)!;
        composition.Composer = Copy(context.Composer, root.Path.Child("composer"));
        composition.Language = Copy(context.Language, root.Path.Child("language"));
        composition.Territory = Copy(context.Territory, root.Path.Child("territory"));
        composition.Category = Copy(context.Category, root.Path.Child("category"));
        composition.Context ??= new EventContext();
        composition.Context.StartTime = Copy(context.StartTime, root.Path.Child("context/start_time"));
        composition.Context.Setting = Copy(context.Setting, root.Path.Child("context/setting"));
        composition.Context.HealthCareFacility ??= Copy(context.HealthCareFacility, root.Path.Child("context/health_care_facility"));

        if (!issues.Truncated)
        {
            BuildMandatory.Check(composition, root, issues);
        }

        return composition;
    }

    private object? Create(PlannedOccurrence node)
    {
        if (node.Assignment is { } write)
        {
            return Copy(write.Value, write.Path, node.StorageTypes);
        }

        if (node.Type is not { } type || type.Storage.IsEnumeration)
        {
            issues.Add(node.Path, "Assign a value at this path; it does not describe a constructible RM object.");
            return null;
        }

        var instance = type.Storage.Create();
        if (instance is Locatable locatable)
        {
            Describe(node, locatable);
        }

        if (instance is Entry entry)
        {
            entry.Language = Copy(context.Language, node.Path.Child("language"));
            entry.Subject = Copy(context.Subject, node.Path.Child("subject"));
            if (!node.Children.ContainsKey("encoding"))
            {
                entry.Encoding = Copy(context.DefaultEncoding, node.Path.Child("encoding"));
            }
        }

        foreach (var children in node.Children.Values)
        {
            Attach(instance, node.Path, children);
        }

        // RmValidator cannot distinguish the CLR default (such as 0d) from a supplied value.
        foreach (var attribute in type.Logical.Attributes)
        {
            if (attribute.IsMandatory && !attribute.AcceptsNull && !attribute.IsContainer && attribute.ElementClrType.IsValueType
                && !node.Children.ContainsKey(attribute.Name))
            {
                issues.Add(node.Path.Child(attribute.Name), "Assign this mandatory value explicitly.");
            }
        }

        return instance;
    }

    private void Attach(object parent, DiagnosticPath path, List<PlannedOccurrence> children)
    {
        var attribute = children[0].Attribute!;
        if (!attribute.IsContainer)
        {
            var occurrence = children[0];
            var child = Create(occurrence);
            if (child is not null)
            {
                attribute.Set(parent, child);
                if (parent is Element && attribute.Name == NullFlavour.Attribute && child is DvCodedText flavour
                    && NullFlavour.Check(flavour, occurrence.Path) is { } finding)
                {
                    issues.Add(finding.Path, finding.Description);
                }
            }

            return;
        }

        if (RmCollectionFactory.Create(attribute) is not IList list)
        {
            issues.Add(path.Child(attribute.Name), "The RM list storage shape is not supported.");
            return;
        }

        for (var i = 0; i < children.Count; i++)
        {
            list.Add(Create(children[i]));
        }

        attribute.Set(parent, list);
    }

    private void Describe(PlannedOccurrence node, Locatable locatable)
    {
        locatable.ArchetypeNodeId = node.Constraint?.NodeId;
        if (node.Name is { Text.Length: > 0 } name)
        {
            locatable.Name = name.Code is null
                ? new DvText { Value = name.Text }
                : new DvCodedText
                {
                    Value = name.Text,
                    DefiningCode = new Rm.CodePhrase
                    {
                        TerminologyId = new TerminologyId { Value = name.Terminology },
                        CodeString = name.Code,
                    },
                };
        }
        else
        {
            issues.Add(node.Path.Child("name"),
                "The node has no unambiguous name. Use a name/value predicate to select an admitted name when the template lists multiple names.");
        }

        if (node.Constraint?.UseSite is CArchetypeRoot archetype)
        {
            var templateId = locatable is Composition ? template.TemplateId : archetype.TemplateId;
            locatable.ArchetypeDetails = new Archetyped
            {
                ArchetypeId = new ArchetypeId { Value = archetype.ArchetypeId },
                TemplateId = string.IsNullOrWhiteSpace(templateId) ? null : new TemplateId { Value = templateId },
                RmVersion = RmRelease.Version,
            };
        }
    }

    private void Require(object? value, string path)
    {
        if (value is null)
        {
            issues.Add(DiagnosticPath.Field(path.AsMemory()), "Supply this required field in ConstructionContext.");
        }
    }

    private T? Copy<T>(T? value, DiagnosticPath path, IReadOnlyDictionary<object, RmTypeInfo>? storageTypes = null)
        where T : class
    {
        var copy = new RmInputCopy(storageTypes);
        if (copy.TryCopy(value, path, out var result))
        {
            return (T?)result;
        }

        issues.Add(copy.Issue!.Path, copy.Issue.Description);
        return null;
    }
}
