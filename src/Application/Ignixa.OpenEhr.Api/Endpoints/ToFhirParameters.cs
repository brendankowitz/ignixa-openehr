// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The <c>$tofhir</c> request body: the IG's <c>Parameters</c> resource, read into the fields of
/// <see cref="ToFhirQuery"/>. Known parameters: <c>composition</c> (<c>valueString</c>), <c>ehr_id</c>
/// (<c>valueString</c>, a UUID read as the openEHR routes read <c>{ehr_id}</c>), <c>uid</c> (<c>valueString</c>, an Ignixa
/// extension of the IG, checked as the composition read's <c>{uid_based_id}</c> and passed as text) and <c>patient</c>
/// (any form; only its presence is passed). A parameter that is absent is null. Everything else about the request
/// (exactly one source, <c>patient</c> not supported yet) is the Application's to decide.
/// </summary>
/// <remarks>
/// A body that is not JSON (duplicate member names included), is not a JSON object with <c>resourceType</c>
/// <c>Parameters</c>, or whose <c>parameter</c> is not an array of objects each with a string <c>name</c>, an unknown or
/// repeated parameter, or a known one without its <c>valueString</c> is <see cref="OpenEhrProblem.Invalid"/> with a fixed
/// sentence: a known parameter is named, an unknown one is not, and no value is ever quoted. So is text the read decodes
/// that is not valid Unicode (<see cref="NotUnicode"/>). System.Text.Json decodes lazily, so only the text the read
/// touches is checked: every escaped member name, anywhere (the duplicate-name check of <c>Parse</c>), the member names
/// it looks up, and the <c>resourceType</c>, <c>name</c> and <c>valueString</c> values. Other members of the resource and
/// of a parameter are not read, so text there that is not valid Unicode (<c>"meta":"\uD800"</c>, an unescaped member
/// name with a byte that is not UTF-8, a <c>valueReference</c> string) is accepted unread: it is never echoed or passed on.
/// </remarks>
internal sealed record ToFhirParameters(string? Composition, Guid? EhrId, string? Uid, bool PatientSupplied)
{
    public const string NotJson = "The request body is not valid JSON.";
    public const string NotUnicode = "The request body has text that is not valid Unicode.";
    public const string NotParameters = "The request body is not a FHIR Parameters resource.";
    public const string UnknownParameter = "The Parameters resource has an unknown parameter.";
    public const string UidInvalid = "The uid parameter is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).";

    private const string CompositionName = "composition";
    private const string EhrIdName = "ehr_id";
    private const string UidName = "uid";
    private const string PatientName = "patient";

    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false };

    /// <summary>Reads <paramref name="body"/>, or the problem with it.</summary>
    public static OpenEhrResult<ToFhirParameters> Read(ReadOnlyMemory<byte> body)
    {
        (string? Composition, string? EhrId, string? Uid, bool PatientSupplied) texts;
        try
        {
            using JsonDocument document = JsonDocument.Parse(body, DocumentOptions);
            if (Walk(document.RootElement, out texts) is { } problem)
            {
                return problem;
            }
        }
        catch (JsonException)
        {
            return Invalid(NotJson);
        }
        catch (InvalidOperationException)
        {
            // JsonDocument decodes a string value or a member name only when it is read: the duplicate-name check of
            // Parse, TryGetProperty, GetString. Text that is not valid Unicode (a lone surrogate escape, a byte that is not
            // UTF-8) then throws InvalidOperationException. Only the parse and the walk run here, and the walk checks each
            // value's kind before it reads it, so this is a decoding failure; everything after the walk runs outside.
            return Invalid(NotUnicode);
        }

        return FromTexts(texts);
    }

    /// <summary>The query for <paramref name="tenantId"/> these parameters make.</summary>
    public ToFhirQuery ToQuery(TenantId tenantId) => new(tenantId, Composition, EhrId, Uid, PatientSupplied);

    // Reads the resource's shape and the known parameters' raw text; nothing but JsonDocument and JsonElement access.
    private static OpenEhrProblem.Invalid? Walk(JsonElement root, out (string? Composition, string? EhrId, string? Uid, bool PatientSupplied) texts)
    {
        texts = default;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("resourceType", out JsonElement resourceType)
            || resourceType.ValueKind != JsonValueKind.String
            || resourceType.GetString() != "Parameters")
        {
            return Invalid(NotParameters);
        }

        if (!root.TryGetProperty("parameter", out JsonElement parameters))
        {
            return null;
        }

        if (parameters.ValueKind != JsonValueKind.Array)
        {
            return Invalid(NotParameters);
        }

        Dictionary<string, JsonElement> byName = new(StringComparer.Ordinal);
        foreach (JsonElement parameter in parameters.EnumerateArray())
        {
            if (parameter.ValueKind != JsonValueKind.Object
                || !parameter.TryGetProperty("name", out JsonElement nameElement)
                || nameElement.ValueKind != JsonValueKind.String)
            {
                return Invalid(NotParameters);
            }

            string name = nameElement.GetString()!;
            if (name is not (CompositionName or EhrIdName or UidName or PatientName))
            {
                return Invalid(UnknownParameter);
            }

            if (!byName.TryAdd(name, parameter))
            {
                return Invalid($"The {name} parameter is repeated.");
            }
        }

        if (ValueString(byName, CompositionName, out string? composition) is { } compositionProblem)
        {
            return compositionProblem;
        }

        if (ValueString(byName, EhrIdName, out string? ehrId) is { } ehrIdProblem)
        {
            return ehrIdProblem;
        }

        if (ValueString(byName, UidName, out string? uid) is { } uidProblem)
        {
            return uidProblem;
        }

        texts = (composition, ehrId, uid, byName.ContainsKey(PatientName));

        return null;
    }

    // ehr_id and uid are checked as the openEHR routes check them, on the text the walk read.
    private static OpenEhrResult<ToFhirParameters> FromTexts((string? Composition, string? EhrId, string? Uid, bool PatientSupplied) texts)
    {
        Guid? ehrId = null;
        if (texts.EhrId is not null)
        {
            OpenEhrResult<Guid> parsed = EhrRouteParameters.Uuid(texts.EhrId, EhrIdName);
            if (!parsed.IsSuccess)
            {
                return parsed.Problem;
            }

            ehrId = parsed.Value;
        }

        if (texts.Uid is not null && !EhrRouteParameters.IsUidBased(texts.Uid))
        {
            return Invalid(UidInvalid);
        }

        return new ToFhirParameters(texts.Composition, ehrId, texts.Uid, texts.PatientSupplied);
    }

    // The valueString of a known parameter (null when the parameter is absent), or the problem when it has none.
    private static OpenEhrProblem.Invalid? ValueString(Dictionary<string, JsonElement> byName, string name, out string? value)
    {
        value = null;
        if (!byName.TryGetValue(name, out JsonElement parameter))
        {
            return null;
        }

        if (!parameter.TryGetProperty("valueString", out JsonElement valueString) || valueString.ValueKind != JsonValueKind.String)
        {
            return Invalid($"The {name} parameter must have a valueString.");
        }

        value = valueString.GetString();

        return null;
    }

    private static OpenEhrProblem.Invalid Invalid(string error) => new([error]);
}
