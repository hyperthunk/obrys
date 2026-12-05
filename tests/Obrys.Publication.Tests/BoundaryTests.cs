// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Xml.Linq;

namespace Obrys.Publication.Tests;

/// <summary>OB-KDR-003 decision 3: Obrys.Publication depends on Obrys.Application alone.</summary>
[TestClass]
public sealed class BoundaryTests
{
    private static readonly string[] Forbidden = ["Obrys.Domain", "Obrys.Store", "Obrys.Eligibility"];

    [TestMethod]
    public void ProjectFileReferencesObrysApplicationAlone()
    {
        var project = XDocument.Load(ProjectFile("Obrys.Publication"));
        var projectReferences = project.Descendants("ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension((string?)e.Attribute("Include") ?? ""))
            .ToArray();
        var packageReferences = project.Descendants("PackageReference")
            .Select(e => (string?)e.Attribute("Include") ?? "")
            .ToArray();

        CollectionAssert.AreEqual(new[] { "Obrys.Application" }, projectReferences);
        CollectionAssert.DoesNotContain(packageReferences, "Obrys.Domain");
        CollectionAssert.DoesNotContain(packageReferences, "Obrys.Store");
        CollectionAssert.DoesNotContain(packageReferences, "Obrys.Eligibility");
    }

    [TestMethod]
    public void AssemblyDoesNotReferenceDomainOrStore()
    {
        var referenced = typeof(AssetListDocument).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name)
            .ToArray();

        foreach (var name in Forbidden)
        {
            CollectionAssert.DoesNotContain(referenced, name);
        }
    }

    private static string ProjectFile(string project)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        Assert.IsNotNull(directory, "The repository root was not found above the test output.");
        return Path.Combine(directory.FullName, "src", project, project + ".csproj");
    }
}
