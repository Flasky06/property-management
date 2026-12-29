using Microsoft.AspNetCore.Mvc;
using NetArchTest.Rules;
using PropertyManagement.Controllers;
using PropertyManagement.Repositories;

namespace PropertyManagement.Tests;

/// <summary>Keeps each layer to its own job: controllers, then services, then repositories, models and entities.</summary>
public sealed class LayerTests
{
    private const string AspNetCore = "Microsoft.AspNetCore";
    private const string Controllers = "PropertyManagement.Controllers";
    private const string Services = "PropertyManagement.Services";
    private const string Repositories = "PropertyManagement.Repositories";
    private const string Models = "PropertyManagement.Models";
    private const string Entities = "PropertyManagement.Entities";

    [Theory]
    [InlineData(Entities, AspNetCore, Controllers, Services, Repositories, Models)]
    [InlineData(Models, AspNetCore, Controllers, Services, Repositories)]
    [InlineData(Repositories, AspNetCore, Controllers)]
    [InlineData(Services, AspNetCore, Controllers, Repositories + ".InMemory", "PropertyManagement.Security")]
    [InlineData(Controllers, Repositories)]
    public void A_layer_uses_only_the_layers_below_it(string layer, params string[] forbidden)
    {
        var result = Types.InAssembly(typeof(ApiController).Assembly)
            .That().ResideInNamespace(layer)
            .ShouldNot().HaveDependencyOnAny(forbidden)
            .GetResult();

        Assert.Empty(result.FailingTypeNames ?? []);
    }

    [Fact]
    public void Controllers_never_handle_entities()
    {
        var entities = typeof(ApiController).Assembly.GetTypes()
            .Where(type => type.Namespace == Entities && !type.IsEnum && !type.IsNested)
            .Select(type => type.FullName!)
            .ToArray();

        var result = Types.InAssembly(typeof(ApiController).Assembly)
            .That().ResideInNamespace(Controllers)
            .ShouldNot().HaveDependencyOnAny(entities)
            .GetResult();

        Assert.NotEmpty(entities);
        Assert.Empty(result.FailingTypeNames ?? []);
    }

    /// <summary>Records are voided, with a reason, so that nothing disappears.</summary>
    [Fact]
    public void Nothing_can_be_deleted()
    {
        var types = typeof(ApiController).Assembly.GetTypes();
        var deleteEndpoints = types.SelectMany(type => type.GetMethods()).Where(method => method.IsDefined(typeof(HttpDeleteAttribute), inherit: true));
        var deleteMethods = types
            .Where(type => type.Namespace?.StartsWith(Repositories, StringComparison.Ordinal) == true)
            .SelectMany(type => type.GetMethods())
            .Where(method => method.Name.StartsWith("Delete", StringComparison.Ordinal) || method.Name.StartsWith("Remove", StringComparison.Ordinal));

        Assert.Empty(deleteEndpoints.Concat(deleteMethods).Select(method => $"{method.DeclaringType}.{method.Name}"));
    }

    [Fact]
    public void The_trail_can_only_be_added_to_and_read() =>
        Assert.Equal(["AddAsync", "SearchAsync"], typeof(ITrailRepository).GetMethods().Select(method => method.Name).Order());

    [Fact]
    public void Controllers_receive_service_interfaces()
    {
        var parameters = typeof(ApiController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(type => type.GetConstructors())
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .ToList();

        Assert.NotEmpty(parameters);
        Assert.All(parameters, type => Assert.True(type.IsInterface && type.Namespace == Services, type.FullName));
    }
}
