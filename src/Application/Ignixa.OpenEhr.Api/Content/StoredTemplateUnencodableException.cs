// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// A stored template's text cannot be written in any character encoding: it has an unpaired surrogate, which upload
/// never stores (strict decoding cannot produce one). It is the Api's counterpart of the Application's
/// <see cref="Application.Templates.StoredTemplateUnparseableException"/>: a server fault, answered with the same fixed
/// stored-template 500.
/// </summary>
/// <remarks>
/// The message is fixed and there is no <see cref="Exception.InnerException"/>: the encoder's own failure names the
/// offending character and its index, which is template text.
/// </remarks>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance has the fixed message and no inner exception; only the template encoder creates it.")]
public sealed class StoredTemplateUnencodableException : Exception
{
    /// <summary>The message of every instance.</summary>
    public const string FixedMessage = "A stored operational template has text no character encoding can write.";

    internal StoredTemplateUnencodableException()
        : base(FixedMessage)
    {
    }
}
