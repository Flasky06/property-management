using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PropertyManagement.Entities;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>
/// Writes the trail. Storage calls it for every record it saves, so no service has to remember to, and a new kind
/// of record is covered without extra code.
/// </summary>
public sealed class TrailRecorder(ITrailRepository trail, TrailActor actor, TimeProvider clock)
{
    private const string Hidden = "(hidden)";

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Fields = new();

    /// <param name="before">The record as it was stored, or null if it is new.</param>
    public Task RecordSaveAsync(object key, object? before, object after)
    {
        if (after.GetType().IsDefined(typeof(NotInTrailAttribute)) || Compare(before, after) is not { Count: > 0 } changes)
        {
            return Task.CompletedTask;
        }

        var action = before is null ? TrailAction.Added
            : changes.Exists(change => change is { Field: "voided", Before: null }) ? TrailAction.Voided
            : TrailAction.Changed;
        return AddAsync(
            (after as OrganizationEntity)?.OrganizationId ?? actor.OrganizationId,
            actor.UserId,
            action,
            after,
            after is Membership membership ? membership.UserId : key,
            changes);
    }

    public Task RecordSignInAsync(TrailAction action, User account, int? organizationId) =>
        AddAsync(organizationId, action == TrailAction.SignInFailed ? null : account.Id, action, account, account.Id, []);

    private Task AddAsync(
        int? organizationId, Guid? userId, TrailAction action, object record, object recordId, IReadOnlyList<TrailChange> changes) =>
        trail.AddAsync(new TrailEntry(
            EntityId.New(), clock.GetUtcNow(), organizationId, userId, action, record.GetType().Name, recordId.ToString()!, NameOf(record), changes));

    private static List<TrailChange> Compare(object? before, object after)
    {
        List<TrailChange> changes = [];
        foreach (var field in Fields.GetOrAdd(after.GetType(), FindFields))
        {
            var (old, current) = (before is null ? null : Show(field.GetValue(before)), Show(field.GetValue(after)));
            if (old == current)
            {
                continue;
            }

            var hidden = field.GetCustomAttribute<HiddenInTrailAttribute>();
            var name = hidden?.ShownAs ?? JsonNamingPolicy.CamelCase.ConvertName(field.Name);
            changes.Add(hidden is null
                ? new TrailChange(name, old, current)
                : new TrailChange(name, old is null ? null : Hidden, current is null ? null : Hidden));
        }

        return changes;
    }

    /// <summary>Leaves out values that are worked out from others, and the IDs that every entry already has.</summary>
    private static PropertyInfo[] FindFields(Type type) =>
        [.. type.GetProperties().Where(field =>
            (field.CanWrite || field.PropertyType.IsAssignableTo(typeof(ICollection)))
            && !field.IsDefined(typeof(NotInTrailAttribute))
            && field.Name != nameof(OrganizationEntity.Id)
            && !(field.Name == nameof(OrganizationEntity.OrganizationId) && type.IsAssignableTo(typeof(OrganizationEntity))))];

    private static string? Show(object? value) => value switch
    {
        null or "" or ICollection { Count: 0 } => null,
        string text => text,
        _ => JsonSerializer.Serialize(value, Json).Trim('"'),
    };

    private static string? NameOf(object record) => record switch
    {
        User user => user.FullName,
        Organization organization => organization.Name,
        Role role => role.Name,
        Party party => party.DisplayName,
        Property property => property.Name,
        UnitCategory category => category.Name,
        Unit unit => unit.UnitNumber,
        UnitKind kind => kind.Name,
        AttributeDefinition definition => definition.Name,
        ChargeType chargeType => chargeType.Name,
        PaymentMethod method => method.Name,
        Lease lease => lease.Reference ?? string.Join(", ", lease.Units.Select(unit => unit.Name)),
        Invoice invoice => invoice.Reference,
        Payment payment => payment.Reference,
        WriteOff writeOff => writeOff.Reference,
        UtilityBill bill => $"{bill.UnitNumber} {bill.ChargeName}",
        Document document => document.FileName,
        Invitation invitation => invitation.SentTo,
        MessageTemplate template => template.Name,
        Notification notification => notification.TemplateName,
        PlatformInvoice invoice => invoice.ClientName,
        _ => null,
    };
}
