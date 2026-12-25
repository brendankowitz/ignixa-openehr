// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>Why a physical delete is performed: the <c>reason</c> query value of the tenant-admin purge routes, sent by its exact name.</summary>
public enum OpenEhrPurgeReason
{
    /// <summary>Erasure of personal data on a data subject's request. The server's default.</summary>
    GdprErasure,

    /// <summary>Removal of data stored by mistake, such as an EHR created for the wrong patient.</summary>
    AdministrativeCorrection,
}
