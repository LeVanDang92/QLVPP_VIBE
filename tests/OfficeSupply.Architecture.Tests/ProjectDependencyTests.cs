using System.Xml.Linq;

namespace OfficeSupply.Architecture.Tests;

public sealed class ProjectDependencyTests
{
    [Theory]
    [InlineData("Domain")]
    [InlineData("Contracts")]
    [InlineData("Application", "Domain")]
    [InlineData("Infrastructure", "Application", "Domain")]
    [InlineData("Persistence", "Application", "Domain")]
    [InlineData("Api", "Application", "Contracts", "Infrastructure", "Persistence")]
    public void ProjectReferences_BackendLayers_MatchApprovedDependencies(string layer, params string[] dependencies)
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "OfficeSupplyManagement.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var projectDirectory = Path.Combine(root.FullName, "src", "backend", $"OfficeSupply.{layer}");
        var project = XDocument.Load(Path.Combine(projectDirectory, $"OfficeSupply.{layer}.csproj"));

        var actual = project.Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .Select(path => Path.GetFullPath(Assert.IsType<string>(path), projectDirectory))
            .Order(StringComparer.Ordinal);
        var expected = dependencies
            .Select(dependency => Path.GetFullPath(
                $"../OfficeSupply.{dependency}/OfficeSupply.{dependency}.csproj", projectDirectory))
            .Order(StringComparer.Ordinal);

        Assert.Equal(expected, actual);
        if (layer is "Domain" or "Contracts")
        {
            Assert.Empty(project.Descendants("PackageReference"));
        }
    }
}
