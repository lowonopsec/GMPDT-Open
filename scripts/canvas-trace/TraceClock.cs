// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace PaintClone;

internal readonly struct TraceClock(string name, long start) : IDisposable
{
    internal static readonly Dictionary<string, double> Times = new();
    internal static TraceClock Start(string name) => new(name, Stopwatch.GetTimestamp());
    public void Dispose()
    {
        lock (Times)
            Times[name] = Times.GetValueOrDefault(name) + Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
}
