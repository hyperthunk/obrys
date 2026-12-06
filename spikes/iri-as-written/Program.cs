// SPDX-License-Identifier: MPL-2.0
// Can the store hold an IRI as written at every door, on dotNetRdf.Core 3.5.2. See README.md.
using System.Runtime.CompilerServices;

Codec.Off = args.Contains("fault");
Rep.P($"IRI as written on dotNetRdf.Core 3.5.2, .NET {Environment.Version}, {DateTime.UtcNow:yyyy-MM-dd}{(Codec.Off ? ", seeded fault: the encoding is off" : "")}");
if (!Codec.Off) { Doors.Run(); Mechanisms.Run(); }
Boundary.Run();
Rep.P(Rep.Failed.Count == 0 ? $"\nDONE, {Rep.Checks} checks, every check passed" : $"\nDONE, {Rep.Failed.Count} of {Rep.Checks} checks failed:\n  " + string.Join("\n  ", Rep.Failed));
if (!Codec.Off) File.WriteAllText(Path.Combine(Here(), "results.txt"), Rep.Log.ToString());
return Rep.Failed.Count == 0 ? 0 : 1;

static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path);
