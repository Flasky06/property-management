using System.Text.RegularExpressions;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IAttributeDefinitionService
{
    Task<Result<AttributeDefinitionResponse>> CreateAsync(AttributeDefinitionRequest request, CancellationToken cancellationToken);

    /// <summary>Changes the wording only. The data type and usage class are fixed, because values already depend on them.</summary>
    Task<Result<AttributeDefinitionResponse>> RenameAsync(Guid attributeDefinitionId, RenameAttributeRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<AttributeDefinitionResponse>> ListAsync(CancellationToken cancellationToken);
}

public sealed partial class AttributeDefinitionService(
    IAttributeDefinitionRepository definitions,
    ICurrentOrganization organization) : IAttributeDefinitionService
{
    public async Task<Result<AttributeDefinitionResponse>> CreateAsync(AttributeDefinitionRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var code = check.Required(nameof(request.Code), request.Code, 50).ToLowerInvariant();
        check.Check(code.Length == 0 || CodePattern().IsMatch(code), nameof(request.Code), "Start with a letter, then use letters, digits and underscores.");
        var name = check.Required(nameof(request.Name), request.Name, 100);
        var dataType = check.RequiredChoice(nameof(request.DataType), request.DataType);
        var unitOfMeasure = check.Optional(nameof(request.UnitOfMeasure), request.UnitOfMeasure, 20);
        if (request.UsageClass is not null)
        {
            check.RequiredChoice(nameof(request.UsageClass), request.UsageClass);
        }

        if (check.Failed)
        {
            return check.ToError();
        }

        if ((await definitions.ListAsync(cancellationToken)).Any(definition => definition.Code == code))
        {
            return Error.Conflict("attribute.duplicate_code", $"Another attribute already uses the code {code}.");
        }

        var definition = new AttributeDefinition
        {
            OrganizationId = organization.Id,
            Code = code,
            Name = name,
            DataType = dataType,
            UnitOfMeasure = unitOfMeasure,
            UsageClass = request.UsageClass,
        };
        await definitions.SaveAsync(definition, cancellationToken);
        return AttributeDefinitionResponse.From(definition);
    }

    public async Task<Result<AttributeDefinitionResponse>> RenameAsync(
        Guid attributeDefinitionId, RenameAttributeRequest request, CancellationToken cancellationToken)
    {
        if (await definitions.FindAsync(attributeDefinitionId, cancellationToken) is not { } definition)
        {
            return Error.NotFound("attribute.not_found", "This attribute was not found.");
        }

        if (definition.ChangedSince(request.Version))
        {
            return Versions.Changed;
        }

        var check = new Validation();
        var name = check.Required(nameof(request.Name), request.Name, 100);
        var unitOfMeasure = check.Optional(nameof(request.UnitOfMeasure), request.UnitOfMeasure, 20);
        if (check.Failed)
        {
            return check.ToError();
        }

        definition.Name = name;
        definition.UnitOfMeasure = unitOfMeasure;
        await definitions.SaveAsync(definition, cancellationToken);
        return AttributeDefinitionResponse.From(definition);
    }

    public async Task<IReadOnlyList<AttributeDefinitionResponse>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await definitions.ListAsync(cancellationToken)).OrderBy(definition => definition.Name).Select(AttributeDefinitionResponse.From)];

    [GeneratedRegex(@"^[a-z][a-z0-9_]*\z")]
    private static partial Regex CodePattern();
}
