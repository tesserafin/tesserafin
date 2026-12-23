using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Tesserafin.Controller.Entities;
using Xunit;

namespace Tesserafin.Server.Tests.Architecture;

/// <summary>
/// What the projects of the server must not depend on, directly or through another project.
/// </summary>
public sealed class DependencyRulesTests
{
    private static readonly string[] _playbackDomain =
    [
        "Tesserafin.Playback.Decision",
        "Tesserafin.Playback.Engine",
        "Tesserafin.Playback.Execution",
    ];

    private static readonly Lazy<Dictionary<string, XDocument>> _projects = new(LoadProjects);

    /// <summary>
    /// Shared values and service contracts do not know how the server stores them.
    /// </summary>
    /// <param name="project">The project.</param>
    [Theory]
    [InlineData("Tesserafin.Data")]
    [InlineData("Tesserafin.Model")]
    [InlineData("Tesserafin.Controller")]
    public void Contracts_do_not_depend_on_the_database(string project)
    {
        var reached = Reach(project);

        Assert.DoesNotContain("Tesserafin.Database.Implementations", reached);
        Assert.DoesNotContain(reached.SelectMany(Packages), package => package.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
    }

    /// <summary>
    /// The core does not know that the server is reached over HTTP.
    /// </summary>
    [Fact]
    public void The_core_does_not_depend_on_the_api()
        => Assert.DoesNotContain("Tesserafin.Api", Reach("Tesserafin.Server.Core"));

    /// <summary>
    /// The playback domain is pure: it reads no file, no database and no request, so a decision can be
    /// replayed from its inputs alone.
    /// </summary>
    /// <param name="project">The project.</param>
    [Theory]
    [InlineData("Tesserafin.Playback.Decision")]
    [InlineData("Tesserafin.Playback.Engine")]
    [InlineData("Tesserafin.Playback.Execution")]
    public void The_playback_domain_depends_on_nothing_else(string project)
    {
        var reached = Reach(project);

        Assert.Empty(reached.Except(_playbackDomain));
        Assert.Empty(reached.SelectMany(Packages));
    }

    /// <summary>
    /// Entities are data. A service they reach through a static property is one no test can replace and
    /// two servers in one process share.
    /// </summary>
    [Fact]
    public void Entities_hold_no_static_service()
    {
        const BindingFlags DeclaredStatics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var fields = typeof(BaseItem).Assembly.GetTypes()
            .Where(type => type.Namespace?.StartsWith("Tesserafin.Controller.Entities", StringComparison.Ordinal) == true)
            .SelectMany(type => type.GetFields(DeclaredStatics))
            .Where(field => !field.IsInitOnly && !field.IsLiteral && field.FieldType is { IsInterface: true })
            .Select(field => $"{field.DeclaringType!.Name}.{field.Name}");

        Assert.Empty(fields);
    }

    private static HashSet<string> Reach(string project)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([project]);
        while (pending.TryPop(out var next))
        {
            if (reached.Add(next))
            {
                foreach (var reference in Includes(next, "ProjectReference"))
                {
                    pending.Push(Path.GetFileNameWithoutExtension(reference.Replace('\\', '/')));
                }
            }
        }

        return reached;
    }

    private static IEnumerable<string> Packages(string project)
        => Includes(project, "PackageReference").Concat(Includes(project, "FrameworkReference"));

    // Fails on a project that does not exist, so that a rename cannot empty a rule.
    private static IEnumerable<string> Includes(string project, string item)
        => _projects.Value[project].Descendants()
            .Where(element => element.Name.LocalName == item)
            .Select(element => element.Attribute("Include")?.Value)
            .OfType<string>();

    private static Dictionary<string, XDocument> LoadProjects()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Tesserafin.sln")))
        {
            root = root.Parent ?? throw new InvalidOperationException("Tesserafin.sln not found above the test output.");
        }

        return root.EnumerateDirectories("Tesserafin.*")
            .Concat(new DirectoryInfo(Path.Combine(root.FullName, "src")).EnumerateDirectories())
            .SelectMany(directory => directory.EnumerateFiles("*.csproj", SearchOption.AllDirectories))
            .ToDictionary(file => Path.GetFileNameWithoutExtension(file.Name), file => XDocument.Load(file.FullName), StringComparer.Ordinal);
    }
}
