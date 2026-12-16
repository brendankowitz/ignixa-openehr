// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.Tracing;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// An in-process session of one EventSource, by name, at one level and every keyword, for as long as it is not disposed:
/// what an operator's <see cref="EventListener"/> or an EventPipe session (<c>dotnet-trace</c>) turns on.
/// </summary>
internal sealed class EnablingEventListener : EventListener
{
    private readonly string _name;
    private readonly EventLevel _level;

    // The base constructor calls OnEventSourceCreated for every existing source before these fields are set, so the
    // existing sources are enabled here and only those created later by OnEventSourceCreated.
    public EnablingEventListener(string name, EventLevel level)
    {
        _name = name;
        _level = level;
        foreach (EventSource source in EventSource.GetSources().Where(source => source.Name == name))
        {
            EnableEvents(source, level, EventKeywords.All);
        }
    }

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (_name is not null && eventSource.Name == _name)
        {
            EnableEvents(eventSource, _level, EventKeywords.All);
        }
    }
}
