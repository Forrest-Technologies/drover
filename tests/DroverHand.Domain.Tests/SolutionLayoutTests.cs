namespace DroverHand.Domain.Tests;

/// <summary>
/// Holds the dependency direction in docs/architecture/01-solution-layout.md.
/// A new project reference fails here until this table says it is allowed.
/// </summary>
public sealed class SolutionLayoutTests
{
    #region Private Fields

    private static readonly Dictionary<string, string[]> allowedReferences = new()
    {
        ["DroverHand.Contracts"] = [],
        ["DroverHand.Domain"] = ["DroverHand.Contracts"],
        ["DroverHand.Data"] = ["DroverHand.Domain"],
        ["DroverHand.Engine"] = ["DroverHand.Data", "DroverHand.Domain", "DroverHand.Contracts"],
        ["DroverHand.Agents"] = ["DroverHand.Data", "DroverHand.Domain"],
        ["DroverHand.Adapters.Anthropic"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.OpenAICompatible"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.Gemini"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.Venice"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.Mcp"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.LocalFiles"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.DataProtection"] = ["DroverHand.Domain", "DroverHand.Data"],
        ["DroverHand.Adapters.E2B"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.WebPush"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.Honcho"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.SearXng"] = ["DroverHand.Domain"],
        ["DroverHand.Adapters.SystemOne"] = ["DroverHand.Domain"],
        ["DroverHand.Client"] = ["DroverHand.Contracts"],
        ["DroverHand.Presentation"] = ["DroverHand.Client", "DroverHand.Contracts"],
        ["DroverHand.Native"] = ["DroverHand.Presentation", "DroverHand.Client", "DroverHand.Contracts"],
        ["DroverHand.Server"] =
        [
            "DroverHand.Engine",
            "DroverHand.Agents",
            "DroverHand.Adapters.Anthropic",
            "DroverHand.Adapters.OpenAICompatible",
            "DroverHand.Adapters.Gemini",
            "DroverHand.Adapters.Venice",
            "DroverHand.Adapters.Mcp",
            "DroverHand.Adapters.LocalFiles",
            "DroverHand.Adapters.DataProtection",
            "DroverHand.Adapters.E2B",
            "DroverHand.Adapters.WebPush",
            "DroverHand.Adapters.Honcho",
            "DroverHand.Adapters.SearXng",
            "DroverHand.Adapters.SystemOne",
        ],
    };

    private static readonly string[] clientProjects =
        ["DroverHand.Client", "DroverHand.Presentation", "DroverHand.Native"];

    private static readonly string[] serverOnlyProjects = ["DroverHand.Domain", "DroverHand.Data", "DroverHand.Engine"];

    #endregion

    #region Public Methods

    [Fact]
    public void Every_source_project_is_in_the_layout_table()
    {
        var projects = FindSourceProjects().Select(ProjectName);

        projects.Should().BeEquivalentTo(allowedReferences.Keys);
    }

    [Fact]
    public void Project_references_follow_the_dependency_direction()
    {
        foreach (var project in FindSourceProjects())
        {
            var name = ProjectName(project);

            ReadProjectReferences(project).Should().BeSubsetOf(
                allowedReferences[name],
                $"{name} may only reference what docs/architecture/01-solution-layout.md allows");
        }
    }

    [Fact]
    public void Domain_never_references_model_vendor_packages_even_when_the_code_does_not_use_them()
    {
        var references = XDocument.Load(FindSourceProject("DroverHand.Domain"))
            .Descendants("PackageReference")
            .Select(reference => reference.Attribute("Include")?.Value ?? string.Empty);
        references.Should().NotContain(reference => reference.StartsWith("Microsoft.Extensions.AI", StringComparison.Ordinal)
            || reference.StartsWith("OpenAI", StringComparison.Ordinal)
            || reference.StartsWith("Microsoft.Agents", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_compatible_protocol_adapter_references_the_openai_sdk()
    {
        var projects = FindSourceProjects().Where(project => XDocument.Load(project)
            .Descendants("PackageReference")
            .Any(reference => reference.Attribute("Include")?.Value is "OpenAI" or "Microsoft.Extensions.AI.OpenAI"));
        projects.Select(ProjectName).Should().Equal("DroverHand.Adapters.OpenAICompatible");
    }

    [Fact]
    public void Engine_never_references_an_adapter_or_the_agent_runtime()
    {
        var references = ReadProjectReferences(FindSourceProject("DroverHand.Engine"));

        references.Should().NotContain(reference =>
            reference.StartsWith("DroverHand.Adapters.", StringComparison.Ordinal) || reference == "DroverHand.Agents");
    }

    [Fact]
    public void Clients_never_reference_server_side_projects()
    {
        foreach (var client in clientProjects)
        {
            ReadProjectReferences(FindSourceProject(client)).Should().NotIntersectWith(serverOnlyProjects);
        }
    }

    [Fact]
    public void The_native_client_is_only_in_its_own_solution()
    {
        // It needs workloads the main solution's build does not have (docs/architecture/18-native-client.md).
        var root = FindRepositoryRoot();
        XDocument.Load(Path.Combine(root, "DroverHand.slnx")).Descendants("Project")
            .Should().NotContain(project => project.Attribute("Path")!.Value.EndsWith(
                "DroverHand.Native.csproj", StringComparison.Ordinal));
        XDocument.Load(Path.Combine(root, "DroverHand.Native.slnx")).Descendants("Project")
            .Should().ContainSingle(project => project.Attribute("Path")!.Value.EndsWith(
                "DroverHand.Native.csproj", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_solution_format_slnx_is_present()
    {
        Directory.GetFiles(FindRepositoryRoot(), "*.sln").Should().BeEmpty();
    }

    #endregion

    #region Repository Lookup

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DroverHand.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException("DroverHand.slnx was not found above the test directory.");
    }

    private static string[] FindSourceProjects() =>
        Directory.GetFiles(Path.Combine(FindRepositoryRoot(), "src"), "*.csproj", SearchOption.AllDirectories);

    private static string FindSourceProject(string name) =>
        FindSourceProjects().Single(project => ProjectName(project) == name);

    private static string ProjectName(string projectPath) => Path.GetFileNameWithoutExtension(projectPath);

    private static List<string> ReadProjectReferences(string projectPath) =>
    [
        .. XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(reference => reference.Attribute("Include")?.Value ?? string.Empty)
            .Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))
    ];

    #endregion
}
