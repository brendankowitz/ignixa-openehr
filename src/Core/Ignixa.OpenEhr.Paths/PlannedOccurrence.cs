// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

internal sealed class PlannedOccurrence(
    DiagnosticPath path,
    TemplateNode? constraint,
    RmValueTypeResolution? type,
    RmAttributeInfo? attribute,
    RmAttributeInfo? logicalAttribute,
    string? key,
    PlannedOccurrence.LocatableName? name)
{
    public DiagnosticPath Path { get; } = path;

    public TemplateNode? Constraint { get; } = constraint;

    public RmValueTypeResolution? Type { get; } = type;

    public RmAttributeInfo? Attribute { get; } = attribute;

    public RmAttributeInfo? LogicalAttribute { get; } = logicalAttribute;

    public string? Key { get; } = key;

    public LocatableName? Name { get; } = name;

    public Dictionary<string, List<PlannedOccurrence>> Children { get; } = new(StringComparer.Ordinal);

    public ConstructionRequest? Assignment { get; set; }

    public IReadOnlyDictionary<object, RmTypeInfo>? StorageTypes { get; set; }

    internal sealed record LocatableName(string Text, string? Terminology = null, string? Code = null);
}
