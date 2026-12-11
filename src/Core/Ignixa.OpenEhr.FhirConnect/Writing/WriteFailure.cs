// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Why a path could not be resolved: a <see cref="FhirConnectIssueCodes"/> value and a message.</summary>
internal readonly record struct WriteFailure(string Code, string Message)
{
    public const string MissingExtensionBody = "an Extension has neither a value nor a child extension";

    public const string BothExtensionBodies = "an Extension has both a value and child extensions (R4 ext-1 allows one)";

    public const string MalformedExtensionBody = "an Extension has a value or child extensions that are present but not well-formed";

    public static WriteFailure Path(string message) => new(FhirConnectIssueCodes.FhirPath, message);

    public static WriteFailure Schema(string message) => new(FhirConnectIssueCodes.FhirSchema, message);

    public static WriteFailure Conflict(string message) => new(FhirConnectIssueCodes.FhirConflict, message);

    public static WriteFailure InvalidValue(string message) => new(FhirConnectIssueCodes.InvalidValue, message);

    public static WriteFailure ResourceWithheld => new(FhirConnectIssueCodes.ResourceWithheld, "security label could not be written; resource withheld");

    public static WriteFailure OmittedReference => new(FhirConnectIssueCodes.UnresolvedReference, "local Reference has no unambiguous emitted target; the entire Reference was omitted");

    /// <summary>Gets the reason a path or value nesting past <see cref="FhirTargetWriter.MaxJsonContainers"/> is refused.</summary>
    public static WriteFailure TooDeep => new(FhirConnectIssueCodes.FhirDepthLimit, $"the write nests deeper than the {FhirTargetWriter.MaxJsonContainers} JSON levels a resource published in a Bundle may reach, so nothing is written");

    /// <summary>Gets the reason a supplied Bundle entry nesting past <see cref="FhirTargetWriter.MaxJsonContainers"/> is refused.</summary>
    public static WriteFailure SuppliedTooDeep => new(FhirConnectIssueCodes.FhirDepthLimit, $"the supplied resource nests deeper than the {FhirTargetWriter.MaxJsonContainers} JSON levels a resource published in a Bundle may reach, so this entry is omitted");

    /// <summary>Gets the reason a supplied Bundle entry holding a value without a faithful JSON form is refused.</summary>
    public static WriteFailure SuppliedUnreadable => Schema("a supplied value has no faithful JSON form (text that is not well-formed UTF-16, a number JSON cannot represent, or a structured CLR value), so this entry is omitted");

    /// <summary>Gets the reason a supplied Bundle entry larger than <see cref="SuppliedWireCheck.MaxSuppliedJsonBytes"/> is refused.</summary>
    public static WriteFailure SuppliedTooLarge => Schema($"the supplied resource is more than the {SuppliedWireCheck.MaxSuppliedJsonBytes / (1024 * 1024)} MiB of UTF-8 JSON a Bundle entry may hold, so this entry is omitted");

    /// <summary>Gets the reason every xhtml (Narrative.div) write is refused in v0.1.</summary>
    public static string NarrativeUnsupportedMessage => "narrative (xhtml) is not supported in v0.1, so it is not written";

    /// <summary>Returns the issue positioned at <paramref name="origin"/>, its message prefixed with the origin's label and attributed to its mapping and openEHR path.</summary>
    public FhirConnectIssue ToIssue(FhirConnectIssueSeverity severity, FhirWriteOrigin origin, string fhirPath) =>
        new(severity, Code, $"{origin.Label}: {Message}", origin.Location.File, origin.Location.Line, origin.Location.Column, string.Empty, FhirPath: fhirPath, OpenEhrPath: origin.OpenEhrPath, MappingName: origin.MappingName);
}
