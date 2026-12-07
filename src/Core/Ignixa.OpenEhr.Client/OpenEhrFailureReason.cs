// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Client;

/// <summary>Why an <see cref="OpenEhrApiException"/> was thrown.</summary>
public enum OpenEhrFailureReason
{
    /// <summary>The server answered with a non-2xx status; the error body, if any, is on the exception.</summary>
    Rejected,

    /// <summary>The server answered with a 2xx status the request does not allow, such as 204 to a read.</summary>
    UnexpectedStatus,

    /// <summary>The status was allowed but the body is not the representation the request expects.</summary>
    UnreadableBody,

    /// <summary>
    /// The body was longer than the <see cref="HttpClient"/>'s <see cref="HttpClient.MaxResponseContentBufferSize"/>, so it
    /// was not read, whatever the status. <see cref="OpenEhrApiException.StatusCode"/> is the server's actual status; on a
    /// non-2xx no error details are read. Raising the limit, not retrying, is the remedy.
    /// </summary>
    BodyTooLarge,
}
