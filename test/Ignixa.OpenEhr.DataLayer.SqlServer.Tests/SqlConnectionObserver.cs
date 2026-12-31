// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics;
using System.Reflection;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Finds the connection that code under test opens with a connection string, through SqlClient's diagnostic events, and
/// ends its pending read as SqlClient's timeout does, but without marking the connection as broken, which SqlClient does
/// just afterwards. SqlClient has no public way to stop there, so this reads its private fields: if a new version of
/// SqlClient fails here, check whether it still closes a reader while a read is pending.
/// </summary>
internal sealed class SqlConnectionObserver : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly string _dataSource;
    private readonly List<IDisposable> _subscriptions = [];
    private SqlConnection? _connection;
    private object? _physical;

    public SqlConnectionObserver(string connectionString)
    {
        _dataSource = new SqlConnectionStringBuilder(connectionString).DataSource;
        _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));
    }

    /// <summary>Whether SqlClient will close the connection whose read failed instead of returning it to the pool.</summary>
    public bool IsDiscarded => (bool)Member(_physical.ShouldNotBeNull(), "IsConnectionDoomed");

    /// <summary>Fails the read that the connection waits for with <paramref name="failure"/>.</summary>
    public void FailPendingRead(SqlException failure)
    {
        _physical = Member(_connection.ShouldNotBeNull(), "InnerConnection");
        var read = (TaskCompletionSource<object>)Member(Member(Member(_physical, "Parser"), "_physicalStateObj"), "_networkPacketTaskSource");
        read.TrySetException(failure).ShouldBeTrue();
    }

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == "SqlClientDiagnosticListener")
        {
            _subscriptions.Add(value.Subscribe(this));
        }
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key.EndsWith("WriteCommandBefore", StringComparison.Ordinal)
            && value.Value?.GetType().GetProperty("Command")?.GetValue(value.Value) is SqlCommand { Connection: { } connection }
            && connection.DataSource == _dataSource)
        {
            _connection = connection;
        }
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose() => _subscriptions.ForEach(subscription => subscription.Dispose());

    private static object Member(object owner, string name)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (Type? type = owner.GetType(); type is not null; type = type.BaseType)
        {
            if ((type.GetProperty(name, Any)?.GetValue(owner) ?? type.GetField(name, Any)?.GetValue(owner)) is { } value)
            {
                return value;
            }
        }

        throw new MissingMemberException(owner.GetType().FullName, name);
    }
}
