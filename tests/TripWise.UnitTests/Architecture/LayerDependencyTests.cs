using System.Reflection;
using TripWise.AI;
using TripWise.Api.Common;
using TripWise.Application;
using TripWise.Domain.Common;
using TripWise.Infrastructure;

namespace TripWise.UnitTests.Architecture;

/// <summary>
/// Clean Architecture'ın bağımlılık yönünü derlenmiş derlemeler üzerinden doğrular. Bir katman yasak bir
/// katmana başvurmaya başlarsa (ör. Domain'e EF Core eklenirse) bu testler kırılır.
/// </summary>
public sealed class LayerDependencyTests
{
    private static readonly Assembly Domain = typeof(Entity).Assembly;
    private static readonly Assembly Application = ApplicationAssembly.Instance;
    private static readonly Assembly Infrastructure = InfrastructureAssembly.Instance;
    private static readonly Assembly Ai = AiAssembly.Instance;
    private static readonly Assembly Api = typeof(ApiControllerBase).Assembly;

    [Fact]
    public void Domain_references_no_other_project_and_no_framework_library()
    {
        var references = ReferencedNames(Domain);

        Assert.DoesNotContain(references, name => name.StartsWith("TripWise.", StringComparison.Ordinal));

        // Domain yalnızca .NET'in temel kitaplığını kullanır: EF Core, ASP.NET, SqlClient, FluentValidation yok.
        Assert.All(references, name => Assert.True(
            name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib",
            $"Domain beklenmeyen bir derlemeye başvuruyor: {name}"));
    }

    [Fact]
    public void Application_references_only_domain()
    {
        Assert.Equal(["TripWise.Domain"], TripWiseReferences(Application));
    }

    [Fact]
    public void Application_does_not_reference_aspnet_or_sql_server()
    {
        var references = ReferencedNames(Application);

        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.Contains("SqlServer", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.Contains("SqlClient", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_references_application_and_domain_only()
    {
        Assert.Equal(["TripWise.Application", "TripWise.Domain"], TripWiseReferences(Infrastructure));
    }

    [Fact]
    public void Ai_does_not_reference_infrastructure_or_api()
    {
        var references = TripWiseReferences(Ai);

        Assert.DoesNotContain("TripWise.Infrastructure", references);
        Assert.DoesNotContain("TripWise.Api", references);
        Assert.Contains("TripWise.Application", references);
    }

    [Fact]
    public void No_inner_layer_references_api()
    {
        foreach (var assembly in new[] { Domain, Application, Infrastructure, Ai })
        {
            Assert.DoesNotContain("TripWise.Api", TripWiseReferences(assembly));
        }
    }

    [Fact]
    public void Controllers_depend_on_application_abstractions_not_infrastructure()
    {
        var controllers = Api.GetTypes().Where(type => typeof(ApiControllerBase).IsAssignableFrom(type) && !type.IsAbstract).ToList();

        Assert.NotEmpty(controllers);

        foreach (var controller in controllers)
        {
            var parameterTypes = controller.GetConstructors().SelectMany(ctor => ctor.GetParameters()).Select(p => p.ParameterType);

            Assert.All(parameterTypes, type => Assert.False(
                type.Assembly == Infrastructure,
                $"{controller.Name}, Infrastructure tipine doğrudan bağlı: {type.Name}"));
        }
    }

    private static List<string> ReferencedNames(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(reference => reference.Name!).Order(StringComparer.Ordinal)];

    private static List<string> TripWiseReferences(Assembly assembly) =>
        [.. ReferencedNames(assembly).Where(name => name.StartsWith("TripWise.", StringComparison.Ordinal))];
}
