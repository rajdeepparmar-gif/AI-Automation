using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using MyCompany.Api.Controllers;
using MyCompany.Application.Services;
using MyCompany.Domain.Entities;
using MyCompany.Infrastructure.Persistence;

namespace MyCompany.ArchitectureTests;

public sealed class CleanArchitectureTests
{
    private static readonly Assembly DomainAssembly = typeof(User).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(AuthService).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(AppDbContext).Assembly;
    private static readonly Assembly ApiAssembly = typeof(AuthController).Assembly;

    [Fact]
    public void Domain_HasNoDependenciesOnOuterLayersOrFrameworks()
    {
        string[] referenced = DomainAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .ToArray();

        Assert.DoesNotContain("MyCompany.Application", referenced);
        Assert.DoesNotContain("MyCompany.Infrastructure", referenced);
        Assert.DoesNotContain("MyCompany.Api", referenced);
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_DependsOnlyOnDomain_NotInfrastructureOrApi()
    {
        string[] referenced = ApplicationAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .ToArray();

        Assert.Contains("MyCompany.Domain", referenced);
        Assert.DoesNotContain("MyCompany.Infrastructure", referenced);
        Assert.DoesNotContain("MyCompany.Api", referenced);
        Assert.DoesNotContain(referenced, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        Assert.DoesNotContain("Dapper", referenced);
    }

    [Fact]
    public void Infrastructure_DoesNotDependOnApi()
    {
        string[] referenced = InfrastructureAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .ToArray();

        Assert.DoesNotContain("MyCompany.Api", referenced);
    }

    [Fact]
    public void AuthController_DoesNotDependDirectlyOnDbContext()
    {
        ConstructorInfo[] constructors = typeof(AuthController).GetConstructors();
        foreach (ConstructorInfo ctor in constructors)
        {
            foreach (ParameterInfo param in ctor.GetParameters())
            {
                Assert.NotEqual(typeof(AppDbContext), param.ParameterType);
                Assert.DoesNotContain("Infrastructure", param.ParameterType.Namespace ?? string.Empty);
            }
        }
    }

    [Fact]
    public void ApiControllers_ExposeOnlyApprovedAuthEndpoints()
    {
        Type[] controllerTypes = ApiAssembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .ToArray();

        Assert.Single(controllerTypes);
        Assert.Equal(typeof(AuthController), controllerTypes[0]);

        string[] actionNames = typeof(AuthController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .OrderBy(n => n)
            .ToArray();

        Assert.Equal(["Login", "Refresh"], actionNames);
    }

    [Fact]
    public void ApiControllers_HaveApiControllerAttribute()
    {
        Type[] controllerTypes = ApiAssembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .ToArray();

        Assert.All(controllerTypes, controller =>
            Assert.NotNull(controller.GetCustomAttribute<ApiControllerAttribute>()));
    }

    [Fact]
    public void NonProgramApiTypes_DoNotDependOnInfrastructure()
    {
        Type[] nonProgramTypes = ApiAssembly.GetTypes()
            .Where(t => t != typeof(Program))
            .ToArray();

        foreach (Type type in nonProgramTypes)
        {
            foreach (ConstructorInfo ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                foreach (ParameterInfo param in ctor.GetParameters())
                {
                    Assert.DoesNotContain("MyCompany.Infrastructure", param.ParameterType.Namespace ?? string.Empty);
                }
            }
        }
    }
}
