// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Paths in the source view and in diagnostics. A bare resource is read as the one entry of a virtual collection
/// Bundle, so its view paths start with <see cref="BareEntry"/>; diagnostics name it as supplied, from its type.
/// </summary>
internal static class SourcePath
{
    /// <summary>Where a bare resource is in the virtual Bundle.</summary>
    public const string BareEntry = "Bundle.entry[0].resource";

    /// <summary>The path of a source that is not (yet) known to be a resource of a concrete type.</summary>
    public const string Unknown = "Resource";

    /// <summary>Returns the diagnostic path of <paramref name="viewPath"/>; <paramref name="bareType"/> is the bare resource's type, or null for a Bundle.</summary>
    public static string ForDiagnostics(string viewPath, string? bareType)
    {
        if (bareType is null)
        {
            return viewPath;
        }

        if (viewPath.StartsWith(BareEntry, StringComparison.Ordinal) && (viewPath.Length == BareEntry.Length || viewPath[BareEntry.Length] == '.'))
        {
            return bareType + viewPath[BareEntry.Length..];
        }

        return bareType; // The virtual Bundle itself has nothing supplied to position.
    }

    /// <summary>Returns the path of an element of <paramref name="parent"/>: its name, and its index when it repeats.</summary>
    public static string Child(string parent, string name, int? index = null) =>
        index is { } i ? $"{parent}.{name}[{i}]" : $"{parent}.{name}";

    /// <summary>Returns the parent of <paramref name="path"/>, or the empty string for a root.</summary>
    public static string Parent(string path)
    {
        var dot = path.LastIndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? string.Empty : path[..dot];
    }
}
