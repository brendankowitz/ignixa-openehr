// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// The XML namespace canonical XML is written in. Both profiles carry the same RM 1.1.0 elements, attributes and
/// order; only the namespace URI of the openEHR elements differs.
/// </summary>
public enum OpenEhrXmlNamespace
{
    /// <summary>
    /// <c>http://schemas.openehr.org/v2</c> (<see cref="OpenEhrXml.V2NamespaceUri"/>): ITS-XML Release-2.0.0, the namespace of
    /// the RM 1.1.0 schemas. The default.
    /// </summary>
    V2,

    /// <summary>
    /// <c>http://schemas.openehr.org/v1</c> (<see cref="OpenEhrXml.V1NamespaceUri"/>): the namespace EHRbase, Archie and the
    /// openEHR conformance (CNF) fixtures use.
    /// </summary>
    V1,
}
