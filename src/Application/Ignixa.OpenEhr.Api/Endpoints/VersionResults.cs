// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application.Versioning;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The answers that carry one version of a COMPOSITION, EHR_STATUS or FOLDER: its uid as the weak <c>ETag</c> and its commit time
/// as <c>Last-Modified</c> (ITS-REST 1.1.0 overview, "ETag and Last-Modified").
/// </summary>
internal static class VersionResults
{
    /// <summary>
    /// The answer to a committed create or update: <c>ETag</c>, <c>Last-Modified</c> and <c>Location</c> (the resource at
    /// <paramref name="location"/>, the new version), then as <paramref name="prefer"/> asks: no body
    /// (<c>return=minimal</c>, the default; 201 for a create, else 204), <c>{"uid": version uid}</c>
    /// (<c>return=identifier</c>, always JSON) or the committed content (<c>return=representation</c>, in the representation the
    /// request prefers), with 201 for a create and
    /// 200 otherwise. Committed content that the only acceptable representation cannot carry is answered minimal.
    /// </summary>
    /// <exception cref="InvalidOperationException">The version has no content: a create or update always has.</exception>
    public static IResult Written(HttpContext context, OpenEhrPrefer prefer, VersionView version, bool created, params string[] location)
    {
        int status = created ? StatusCodes.Status201Created : StatusCodes.Status200OK;
        SetVersionHeaders(context.Response, version);
        context.Response.Headers.Location = OpenEhrLocation.For(context, location);
        prefer.SetPreferenceApplied(context.Response);
        IResult minimal = created ? TypedResults.StatusCode(StatusCodes.Status201Created) : TypedResults.NoContent();

        return prefer.Return switch
        {
            OpenEhrReturnPreference.Identifier => TypedResults.Json(new ResourceIdentifier(version.Uid.ToString()), statusCode: status),
            OpenEhrReturnPreference.Representation => OpenEhrRmContent.Result(
                context,
                version.Data ?? throw new InvalidOperationException($"Committed version '{version.Uid}' has no content."),
                status,
                minimal),
            _ => minimal,
        };
    }

    /// <summary>
    /// A 200 whose body is <paramref name="body"/> (the version's content or the VERSION) in the representation the request
    /// prefers; a 406 (no representation the request accepts) carries no version headers.
    /// </summary>
    public static IResult Read(HttpContext context, VersionView version, object body)
    {
        IResult result = OpenEhrRmContent.Result(context, body);
        if (result is not OpenEhrErrorResult)
        {
            SetVersionHeaders(context.Response, version);
        }

        return result;
    }

    internal static void SetVersionHeaders(HttpResponse response, VersionView version)
    {
        response.Headers.ETag = OpenEhrETag.Weak(version.Uid.ToString());
        response.Headers.LastModified = OpenEhrLastModified.Format(version.TimeCommitted);
    }
}
