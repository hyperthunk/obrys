// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

namespace Obrys.Web.Tests;

/// <summary>OB-KDR-008, answer 38: the web host's collector is server, concurrent and with dynamic adaptation because its project says so, and the host reports the mode in force at start-up, an override included.</summary>
[TestClass]
public sealed class CollectorTests
{
    private static readonly (string Property, string Setting, string Value)[] Settings =
    [
        ("ServerGarbageCollection", "System.GC.Server", "true"),
        ("ConcurrentGarbageCollection", "System.GC.Concurrent", "true"),
        ("GarbageCollectionAdaptationMode", "System.GC.DynamicAdaptationMode", "1"),
    ];

    /// <summary>The variables that override the collector, removed from a host started by a test so the project's settings are what it runs under.</summary>
    private static readonly string[] Overrides = ["DOTNET_gcServer", "DOTNET_gcConcurrent", "DOTNET_GCDynamicAdaptationMode", "COMPlus_gcServer", "COMPlus_gcConcurrent", "COMPlus_GCDynamicAdaptationMode"];

    [TestMethod]
    public void TheProjectStatesAllThreeSettings()
    {
        var project = XDocument.Load(Path.Combine(RepositoryRoot(), "src", "Obrys.Web", "Obrys.Web.csproj"));

        foreach (var (property, _, value) in Settings)
        {
            var stated = project.Descendants(property).Select(element => element.Value.Trim()).ToArray();
            CollectionAssert.AreEqual(new[] { value }, stated, $"Obrys.Web.csproj must state {property} once as {value}, so no SDK default sets it.");
        }
    }

    [TestMethod]
    public void TheBuiltRuntimeConfigurationCarriesAllThreeSettings()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Obrys.Web.runtimeconfig.json")));
        var properties = document.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");

        foreach (var (_, setting, value) in Settings)
        {
            Assert.IsTrue(properties.TryGetProperty(setting, out var found), $"The web host's runtimeconfig.json does not carry {setting}.");
            Assert.AreEqual(value, found.ToString().ToLowerInvariant(), $"The web host's runtimeconfig.json gives {setting} another value.");
        }
    }

    [TestMethod]
    public void TheDescriptionNamesThisProcessesCollector()
    {
        var described = CollectorMode.Describe();

        StringAssert.StartsWith(described, System.Runtime.GCSettings.IsServerGC ? "collector server, " : "collector workstation, ");
        StringAssert.Contains(described, "dynamic adaptation ");
        Assert.IsFalse(described.Contains("unreported", StringComparison.Ordinal), $"The runtime did not report a variable the line names: {described}");
    }

    [TestMethod]
    public void TheHostStartsUnderTheProjectsMode()
    {
        var line = StartHost([]);

        StringAssert.Contains(line, "collector server, concurrent True, latency Interactive, dynamic adaptation 1,");
    }

    [TestMethod]
    public void TheHostReportsAnOverrideByTheEnvironment()
    {
        var line = StartHost([("DOTNET_gcServer", "0"), ("DOTNET_GCDynamicAdaptationMode", "0")]);

        StringAssert.Contains(line, "collector workstation, concurrent True, latency Interactive, dynamic adaptation 0,");
    }

    /// <summary>RUNTIME ASSUMPTION: on runtime 10.0.15 the environment cannot turn concurrent collection off where runtimeconfig.json turns it on, though it can turn the server collector and dynamic adaptation off. The runbook tells an operator to edit runtimeconfig.json for it. If this fails after an upgrade, the runbook's override of concurrency is wrong.</summary>
    [TestMethod]
    public void TheEnvironmentDoesNotTurnConcurrencyOff()
    {
        var line = StartHost([("DOTNET_gcConcurrent", "0")]);

        StringAssert.Contains(line, "collector server, concurrent True, latency Interactive,");
    }

    /// <summary>Starts the built web host on a port the system picks on the loopback address, with the environment given, and gives the line that reports its collector, then stops it.</summary>
    private static string StartHost((string Name, string Value)[] environment)
    {
        // The host the test runner was started by, where it says, so the web host runs on the same runtime.
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Obrys.Web.dll"));
        start.ArgumentList.Add("--urls");
        start.ArgumentList.Add("http://127.0.0.1:0");

        foreach (var name in Overrides)
        {
            start.Environment.Remove(name);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        using var host = Process.Start(start) ?? throw new InvalidOperationException("The web host did not start.");

        try
        {
            var reading = Task.Run(() =>
            {
                while (host.StandardOutput.ReadLine() is { } line)
                {
                    if (line.Contains("Started with the collector", StringComparison.Ordinal))
                    {
                        return line;
                    }
                }

                return null;
            });

            Assert.IsTrue(reading.Wait(TimeSpan.FromSeconds(60)), "The web host did not report its collector within 60 s.");
            return reading.Result ?? throw new AssertFailedException($"The web host ended without reporting its collector: {host.StandardError.ReadToEnd()}");
        }
        finally
        {
            if (!host.HasExited)
            {
                host.Kill(entireProcessTree: true);
                host.WaitForExit();
            }
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        Assert.IsNotNull(directory, "The repository root was not found above the test output.");
        return directory.FullName;
    }
}
