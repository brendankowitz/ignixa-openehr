// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Handles <see cref="ToFhirQuery"/> (<c>$tofhir</c>, ruling 9): converts one COMPOSITION, inline or stored, with the
/// tenant's FHIR Connect engine (R4, <see cref="ConversionOptions.Default"/>) and returns the engine's Bundle, partial
/// results and issues included. It writes nothing. Top-level resources get <see cref="DeterministicFhirResourceIds"/>.
/// </summary>
/// <remarks>
/// <para>
/// In order, each problem a fixed message that never echoes the request: a <c>patient</c> parameter is
/// <see cref="OpenEhrProblem.Invalid"/> (not supported yet, F154); a tenant without a FHIR Connect engine is
/// <see cref="OpenEhrProblem.NotSupported"/>, before the other parameters are read, as for <c>$toopenehr</c>; anything
/// but exactly one source (the <c>composition</c> parameter alone, or <c>ehr_id</c> and <c>uid</c> together) is
/// <see cref="OpenEhrProblem.Invalid"/>.
/// </para>
/// <para>
/// An inline composition over <see cref="MaxCompositionUtf8Bytes"/> UTF-8 bytes is <see cref="OpenEhrProblem.Invalid"/>
/// before it is parsed; it is then read as canonical openEHR JSON for a COMPOSITION (<see cref="OpenEhrJson"/>, depth
/// 256), and anything else (malformed text, another RM type, an unknown attribute) is
/// <see cref="OpenEhrProblem.Invalid"/>, naming at most the line and position of a syntax error, never the reader's
/// message, which can quote the input. It is converted as read: its RM validity is not checked.
/// </para>
/// <para>
/// A stored composition is read exactly as <see cref="GetCompositionHandler"/> reads it (its latest version for a
/// versioned object uid, that version for a version uid), so its problems are that read's: an EHR not in the tenant is
/// <see cref="OpenEhrProblem.EhrNotFound"/>, a uid the EHR does not have (or a <c>uuid::extension</c> one) is
/// <see cref="OpenEhrProblem.NotFound"/>, and a malformed uid is <see cref="OpenEhrProblem.Invalid"/> with a message
/// naming the <c>uid</c> parameter. A deleted composition, which that read answers with its deleted version, is
/// <see cref="OpenEhrProblem.NotFound"/>: there is no content to convert.
/// </para>
/// <para>
/// The template is the COMPOSITION's <c>archetype_details.template_id</c>; none is <see cref="OpenEhrProblem.Invalid"/>,
/// and one that is not among the templates the tenant's engine maps to (ordinal) is the <c>$toopenehr</c>
/// <see cref="OpenEhrProblem.Invalid"/>. Everything the engine reports is a successful view with issues, never a
/// problem. The engine is synchronous and bounded per call, so it runs inline; it observes the token before each
/// top-level resource.
/// </para>
/// </remarks>
public sealed class ToFhirHandler(FhirConnectEngineRegistry registry, IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<ToFhirQuery, OpenEhrResult<ToFhirView>>
{
    /// <summary>
    /// The most UTF-8 bytes an inline composition may have: 8 MiB, the FHIR Connect engine's raw-input bound for
    /// <c>$toopenehr</c>, and below the Api's default JSON body limit of 10 MiB.
    /// </summary>
    public const int MaxCompositionUtf8Bytes = 8 * 1024 * 1024;

    private const string PatientNotSupported = "The patient parameter is not supported.";
    private const string SourceRequired = "Give either the composition parameter, or both the ehr_id and uid parameters.";
    private const string CompositionTooLarge = "The composition parameter is larger than 8388608 UTF-8 bytes.";
    private const string NotCanonical = "The composition parameter is not canonical JSON for a COMPOSITION";
    private const string UidInvalid = "The uid parameter is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID).";
    private const string Deleted = "The composition with this uid is deleted.";
    private const string TemplateIdRequired = "The composition names no template (archetype_details.template_id).";

    private readonly FhirConnectEngineRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    private readonly GetCompositionHandler _compositions = new(ehrs, versionedObjects);

    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<ToFhirView>> HandleAsync(ToFhirQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PatientSupplied)
        {
            return Invalid(PatientNotSupported);
        }

        if (!_registry.TryGet(request.TenantId, out FhirConnectTenantEngine? tenantEngine))
        {
            return new OpenEhrProblem.NotSupported(FhirSourceConverter.NotConfigured);
        }

        OpenEhrResult<Composition> source = request switch
        {
            { CompositionJson: { } json, EhrId: null, Uid: null } => Parse(json),
            { CompositionJson: null, EhrId: { } ehrId, Uid: { } uid } => await ReadAsync(request.TenantId, ehrId, uid, cancellationToken),
            _ => Invalid(SourceRequired),
        };
        if (!source.IsSuccess)
        {
            return source.Problem;
        }

        Composition composition = source.Value;
        if (composition.ArchetypeDetails?.TemplateId?.Value is not { Length: > 0 } templateId)
        {
            return Invalid(TemplateIdRequired);
        }

        if (!tenantEngine.TemplateIds.Contains(templateId))
        {
            return Invalid(FhirSourceConverter.UnknownTemplate);
        }

        var context = new ToFhirContext
        {
            ConversionOptions = ConversionOptions.Default,
            ResourceIdProvider = DeterministicFhirResourceIds.For,
            CancellationToken = cancellationToken,
        };
        FhirConnectResult<JsonObject> result = tenantEngine.Engine.ToFhir(composition, templateId, context);
        return new ToFhirView(result.Value, result.Fidelity, result.Issues);
    }

    private static OpenEhrProblem.Invalid Invalid(string error) => new([error]);

    // The length check first: every char is at least one UTF-8 byte, so a longer string is too large without counting.
    private static OpenEhrResult<Composition> Parse(string json)
    {
        if (json.Length > MaxCompositionUtf8Bytes || Encoding.UTF8.GetByteCount(json) > MaxCompositionUtf8Bytes)
        {
            return Invalid(CompositionTooLarge);
        }

        try
        {
            return OpenEhrJson.Deserialize<Composition>(json);
        }
        catch (OpenEhrJsonException exception)
        {
            // The reader's message and path can quote the input (an unknown attribute's name, a hash key), so only the
            // position of a syntax error is reported, 1-based.
            return Invalid(exception is { LineNumber: { } line, BytePositionInLine: { } position }
                ? string.Create(CultureInfo.InvariantCulture, $"{NotCanonical} (line {line + 1}, position {position + 1}).")
                : NotCanonical + ".");
        }
    }

    private async Task<OpenEhrResult<Composition>> ReadAsync(TenantId tenantId, Guid ehrId, string uid, CancellationToken cancellationToken)
    {
        OpenEhrResult<VersionView> version = await _compositions
            .HandleAsync(new GetCompositionQuery(tenantId, ehrId, uid, VersionAtTime: null), cancellationToken)
            .ConfigureAwait(false);
        if (!version.IsSuccess)
        {
            // Without a time, the read's only Invalid is a malformed uid, which it names by its route parameter.
            return version.Problem is OpenEhrProblem.Invalid ? Invalid(UidInvalid) : version.Problem;
        }

        if (version.Value.IsDeleted)
        {
            return new OpenEhrProblem.NotFound(Deleted);
        }

        return version.Value.Data as Composition
            ?? throw new InvalidOperationException("A composition read returned a version that holds no COMPOSITION; the store is inconsistent.");
    }
}
