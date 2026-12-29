using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

internal sealed record AccountDetails(
    string? FirstName, string? MiddleName, string? LastName, string? Email, string? MobileNumber, string? InitialPassword);

internal static class UserAccounts
{
    private const int MaxFailedSignIns = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private static readonly Error DetailsDoNotMatch = Error.Conflict(
        "user.details_do_not_match",
        "This email or mobile number is already used by an account with different details. Check both with the person.");

    private static readonly Error InvitationNeeded = Error.Conflict(
        "user.invitation_needed", "This person has an account that someone else set up. Send them an invitation instead.");

    public static readonly Error BeyondYourAccess = Error.Forbidden(
        "user.beyond_your_access", "You can only manage users and roles whose permissions you have yourself.");

    public static readonly Error AlreadyAdded = Error.Conflict(
        "user.already_added", "This person is already a user of this organization.");

    public static readonly Error PasswordIsTheirOwn = Error.Conflict(
        "user.account_is_shared", "This person uses this account elsewhere too, so only they can change its password.");

    /// <summary>Checks a password. Five wrong ones in a row lock the account for 15 minutes.</summary>
    /// <param name="user">May be null. That takes as long as a real check, so timing gives nothing away.</param>
    public static async Task<bool> CheckPasswordAsync(
        this IUserRepository users,
        IPasswordHasher passwords,
        User? user,
        string? password,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var isLocked = user?.LockedUntil > now;
        var isRight = passwords.Verify(isLocked ? null : user?.PasswordHash, password ?? "");
        if (user is null || isLocked)
        {
            return false;
        }

        user.FailedSignIns = isRight ? 0 : user.FailedSignIns + 1;
        user.LockedUntil = null;
        if (user.FailedSignIns >= MaxFailedSignIns)
        {
            user.FailedSignIns = 0;
            user.LockedUntil = now + LockDuration;
        }

        await users.SaveAsync(user, cancellationToken);
        return isRight;
    }

    /// <summary>Finds an account by either thing people sign in with.</summary>
    public static async Task<User?> FindByEmailOrMobileAsync(
        this IUserRepository users, string emailOrMobile, CancellationToken cancellationToken)
    {
        if (emailOrMobile.Contains('@'))
        {
            return await users.FindByEmailAsync(emailOrMobile.ToLowerInvariant(), cancellationToken);
        }

        return ContactDetails.FormatMobile(emailOrMobile) is { } mobile
            ? await users.FindByMobileAsync(mobile, cancellationToken)
            : null;
    }

    /// <summary>
    /// Waits for the turn to change an account, and loads it again because it may have changed in the meantime. Dispose the
    /// turn when everything is saved.
    /// </summary>
    /// <param name="found">May be null, and then so is everything returned.</param>
    public static async Task<(User? User, IDisposable? Turn)> OpenAsync(
        this IUserRepository users, ITurns turns, User? found, CancellationToken cancellationToken)
    {
        if (found is null)
        {
            return (null, null);
        }

        var turn = await turns.WaitAsync(TurnFor.Account(found.Id), cancellationToken);
        return (await users.FindAsync(found.Id, cancellationToken), turn);
    }

    /// <summary>Sets a temporary password, unlocks the account and ends all of its sessions. The caller checks who may do this.</summary>
    public static async Task<Error?> ResetPasswordAsync(
        this IUserRepository users,
        ISessionRepository sessions,
        IPasswordHasher passwords,
        User user,
        string? newPassword,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var check = new Validation();
        var password = PasswordRules.Read(check, nameof(ResetPasswordRequest.NewPassword), newPassword, user.Email);
        if (check.Failed)
        {
            return check.ToError();
        }

        user.PasswordHash = passwords.Hash(password);
        user.MustChangePassword = true;
        user.IsEmailConfirmed = false;
        user.IsMobileConfirmed = false;
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        await users.SaveAsync(user, cancellationToken);
        await sessions.RevokeAllAsync(user.Id, exceptSessionId: null, now, cancellationToken);
        return null;
    }

    public static void Roles(this Validation check, IReadOnlyList<Guid> roleIds, IReadOnlyList<Role> allRoles)
    {
        check.Check(roleIds.Count > 0, "RoleIds", "Choose at least one role.");
        check.Check(roleIds.All(roleId => allRoles.Any(role => role.Id == roleId)), "RoleIds", "Choose from this organization's roles.");
    }

    /// <summary>
    /// Finds the person's account, or prepares a new one for the caller to save. Whoever adds an existing user
    /// must already know both their email and mobile number, so adding people cannot be used to look these up.
    /// </summary>
    /// <param name="prefix">Goes before each field name in validation messages.</param>
    public static async Task<Result<(User User, bool HadAccount)>> FindOrPrepareAsync(
        this IUserRepository users,
        IPasswordHasher passwords,
        Validation check,
        AccountDetails details,
        string prefix,
        CancellationToken cancellationToken)
    {
        var name = check.PersonName(prefix, details.FirstName, details.MiddleName, details.LastName);
        var email = ContactDetails.ReadEmail(check, prefix + nameof(details.Email), details.Email, isRequired: true)!.ToLowerInvariant();
        var mobile = ContactDetails.ReadMobile(check, prefix + nameof(details.MobileNumber), details.MobileNumber, isRequired: true) ?? "";

        var byEmail = await users.FindByEmailAsync(email, cancellationToken);
        var byMobile = await users.FindByMobileAsync(mobile, cancellationToken);
        var hasAccount = byEmail is not null || byMobile is not null;
        var password = hasAccount
            ? ""
            : PasswordRules.Read(check, prefix + nameof(details.InitialPassword), details.InitialPassword, email);
        if (check.Failed)
        {
            return check.ToError();
        }

        if (hasAccount)
        {
            if (byEmail is null || byEmail.Id != byMobile?.Id)
            {
                return DetailsDoNotMatch;
            }

            // Whoever created it may still know its password.
            return byEmail.IsEmailConfirmed || byEmail.IsMobileConfirmed ? (byEmail, true) : InvitationNeeded;
        }

        var user = new User
        {
            Email = email,
            FirstName = name.First,
            MiddleName = name.Middle,
            LastName = name.Last,
            MobileNumber = mobile,
            PasswordHash = passwords.Hash(password),
            MustChangePassword = true,
        };
        return (user, false);
    }
}
