using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Services;

/// <summary>Shared by categories and units, which hold attribute values in the same way.</summary>
internal static class AttributeValues
{
    public static Result<List<AttributeValue>> Read(
        IReadOnlyList<AttributeValueRequest> requests, IReadOnlyList<AttributeDefinition> definitions, UsageClass usageClass)
    {
        var check = new Validation();
        var values = new List<AttributeValue>();

        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            var field = $"Attributes[{index}]";

            if (definitions.FirstOrDefault(candidate => candidate.Id == request.AttributeDefinitionId) is not { } definition)
            {
                check.Add(field, "Choose one of the organization's attributes.");
                continue;
            }

            if (values.Any(value => value.AttributeDefinitionId == definition.Id))
            {
                check.Add(field, $"{definition.Name} is listed twice.");
                continue;
            }

            var text = check.Optional(field, request.Text, 500);
            check.Check(Fits(definition, usageClass), field, $"{definition.Name} is only for {definition.UsageClass} units.");
            check.Check(
                HasOnlyTheRightField(definition.DataType, text, request),
                field, $"{definition.Name} needs a {definition.DataType} value and nothing else.");
            values.Add(new AttributeValue(definition.Id, text, request.Number, request.Date, request.YesNo));
        }

        return check.Failed ? check.ToError() : values;
    }

    public static bool Fits(AttributeDefinition definition, UsageClass usageClass) =>
        definition.UsageClass is null || definition.UsageClass == usageClass;

    public static IEnumerable<AttributeValueResponse> Describe(
        IEnumerable<AttributeValue> values, IReadOnlyList<AttributeDefinition> definitions, bool isInherited) =>
        values.Join(
            definitions,
            value => value.AttributeDefinitionId,
            definition => definition.Id,
            (value, definition) => AttributeValueResponse.From(definition, value, isInherited));

    private static bool HasOnlyTheRightField(AttributeDataType dataType, string? text, AttributeValueRequest request) =>
        (text is not null) == (dataType == AttributeDataType.Text)
        && request.Number.HasValue == (dataType == AttributeDataType.Number)
        && request.Date.HasValue == (dataType == AttributeDataType.Date)
        && request.YesNo.HasValue == (dataType == AttributeDataType.YesNo);
}
