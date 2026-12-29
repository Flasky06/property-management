using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Services;

/// <summary>Records who is voiding something, when and why. Every void goes through here, so none lacks a reason.</summary>
public sealed class Voiding(ICurrentUser currentUser, TimeProvider clock)
{
    public Result<Voided> Create(string? reason)
    {
        var check = new Validation();
        var text = check.Required("Reason", reason, 300);
        return check.Failed ? check.ToError() : new Voided(currentUser.Id, clock.GetUtcNow(), text);
    }

    /// <summary>Marks a record as void, for the caller to save.</summary>
    /// <returns>What is wrong with the reason, or null.</returns>
    public Error? Apply(IVoidable record, string? reason)
    {
        var voided = Create(reason);
        if (voided.IsSuccess)
        {
            record.Voided = voided.Value;
        }

        return voided.Error;
    }
}
