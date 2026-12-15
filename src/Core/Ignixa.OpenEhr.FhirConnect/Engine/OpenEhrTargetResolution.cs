// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>The outcome of <see cref="OpenEhrTarget.Resolve"/>: a target, or an issue code with a fixed, value-free message.</summary>
internal sealed class OpenEhrTargetResolution
{
    private OpenEhrTargetResolution(OpenEhrTarget? target, string? code, string? message)
    {
        Target = target;
        Code = code;
        Message = message;
    }

    /// <summary>The target; null exactly when <see cref="Code"/> is set.</summary>
    public OpenEhrTarget? Target { get; }

    /// <summary>One of <see cref="FhirConnectIssueCodes"/> when the path cannot be written; null on success.</summary>
    public string? Code { get; }

    /// <summary>Why the path cannot be written; a fixed text that never quotes the path.</summary>
    public string? Message { get; }

    public static OpenEhrTargetResolution Success(OpenEhrTarget target) => new(target, null, null);

    public static OpenEhrTargetResolution Failure(string code, string message) => new(null, code, message);
}
