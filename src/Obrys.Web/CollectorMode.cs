// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Runtime;

namespace Obrys.Web;

/// <summary>The garbage collector's mode in force in this process, read from the runtime and not from configuration, so the line logged at start-up says what an override actually gave (OB-KDR-008, answer 38).</summary>
public static class CollectorMode
{
    /// <summary>The runtime's configuration variables the line reports, by the names the runtime gives them.</summary>
    private static readonly string[] Reported = ["GCDynamicAdaptationMode", "HeapCount", "GCHeapHardLimit"];

    /// <summary>One line naming the collector, whether it is concurrent, whether dynamic adaptation is on, the heap count and the heap hard limit in bytes as the runtime reports it, 0 where it has none.</summary>
    public static string Describe()
    {
        var variables = GC.GetConfigurationVariables();
        var values = Reported.Select(name => variables.TryGetValue(name, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : "unreported");
        var (adaptation, heaps, limit) = values.ToArray() switch
        {
            [var first, var second, var third] => (first, second, third),
            _ => ("unreported", "unreported", "unreported"),
        };

        return string.Create(
            CultureInfo.InvariantCulture,
            $"collector {(GCSettings.IsServerGC ? "server" : "workstation")}, concurrent {GCSettings.LatencyMode != GCLatencyMode.Batch}, latency {GCSettings.LatencyMode}, dynamic adaptation {adaptation}, heaps {heaps}, heap hard limit {limit}");
    }
}
