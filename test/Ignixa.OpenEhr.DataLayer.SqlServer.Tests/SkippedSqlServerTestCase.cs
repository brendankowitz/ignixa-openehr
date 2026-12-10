// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.ComponentModel;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A test that is reported as skipped with a reason chosen at discovery, as if its <c>Skip</c> were set. It stands in for
/// an inherited <c>[Fact]</c> or <c>[Theory]</c> whose attribute cannot be changed. The reason is serialized with the case
/// so a runner that restores cases from their serialized form (the VSTest adapter) still reports it.
/// </summary>
public sealed class SkippedSqlServerTestCase : XunitTestCase
{
    private const string SkipReasonKey = "SqlServerSkipReason";

    /// <summary>Called by the xUnit deserializer only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete("Called by the de-serializer; should only be called by deriving classes for de-serialization purposes")]
    public SkippedSqlServerTestCase()
    {
    }

    public SkippedSqlServerTestCase(
        IMessageSink diagnosticMessageSink,
        TestMethodDisplay defaultMethodDisplay,
        TestMethodDisplayOptions defaultMethodDisplayOptions,
        ITestMethod testMethod,
        string skipReason)
        : base(diagnosticMessageSink, defaultMethodDisplay, defaultMethodDisplayOptions, testMethod)
    {
        SkipReason = skipReason;
    }

    public override void Serialize(IXunitSerializationInfo data)
    {
        base.Serialize(data);
        data.AddValue(SkipReasonKey, SkipReason);
    }

    public override void Deserialize(IXunitSerializationInfo data)
    {
        base.Deserialize(data);
        SkipReason = data.GetValue<string>(SkipReasonKey);
    }
}
