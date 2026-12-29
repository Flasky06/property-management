using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <param name="WebAppUrl">Where the React app runs. Its invitation page reads the token from the link.</param>
public sealed record InvitationSettings(string WebAppUrl);

/// <summary>
/// Invites clients, their staff and platform team members by email or text. They set up their own account, so
/// nobody else ever knows their password.
/// </summary>
public interface IInvitationService
{
    /// <summary>Invitations waiting for an answer and, if asked for, voided ones.</summary>
    Task<IReadOnlyList<InvitationResponse>> ListAsync(InvitationKind kind, bool includeVoided, CancellationToken cancellationToken);

    /// <summary>Sends a link that works once, for seven days. An earlier open invitation to the same person stops working.</summary>
    Task<Result<InvitationResponse>> InviteAsync(InvitationKind kind, InvitationRequest request, CancellationToken cancellationToken);

    /// <summary>Stops the link from working.</summary>
    Task<Result<InvitationResponse>> VoidAsync(
        InvitationKind kind, Guid invitationId, string? reason, CancellationToken cancellationToken);

    /// <summary>What to show and ask for on the invitation page.</summary>
    Task<Result<InvitationDetails>> FindAsync(string? token, CancellationToken cancellationToken);

    /// <summary>Gives the access. The person then signs in as usual.</summary>
    Task<Result> AcceptAsync(AcceptInvitationRequest request, CancellationToken cancellationToken);
}

public sealed class InvitationService(
    IInvitationRepository invitations,
    IUserRepository users,
    IOrganizationRepository organizations,
    IMembershipRepository memberships,
    IRoleRepository roles,
    ISessionRepository sessions,
    IPasswordHasher passwords,
    IMessageSender messages,
    OrganizationSetup organizationSetup,
    IServiceScopeFactory scopes,
    ICurrentUser currentUser,
    ICurrentOrganization organization,
    InvitationSettings settings,
    Voiding voiding,
    TrailActor trailActor,
    ITurns turns,
    TimeProvider clock) : IInvitationService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private static readonly Error NotFound = Error.NotFound("invitation.not_found", "This invitation was not found.");

    private static readonly Error NoLongerValid = Error.NotFound(
        "invitation.no_longer_valid", "This invitation has expired or was already used. Ask for a new one.");

    public async Task<IReadOnlyList<InvitationResponse>> ListAsync(
        InvitationKind kind, bool includeVoided, CancellationToken cancellationToken)
    {
        var open = await ListOwnAsync(kind, cancellationToken);
        var voided = includeVoided ? await invitations.ListVoidedAsync(kind, OwnerOf(kind), cancellationToken) : [];
        return [.. open.Concat(voided).OrderByDescending(invitation => invitation.SentAt).Select(InvitationResponse.From)];
    }

    public async Task<Result<InvitationResponse>> InviteAsync(
        InvitationKind kind, InvitationRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var (channel, sendTo) = ReadDestination(check, nameof(request.EmailOrMobile), request.EmailOrMobile);
        IReadOnlyList<Role> allRoles = [];
        IReadOnlyList<Guid> roleIds = [];
        if (kind == InvitationKind.Staff)
        {
            allRoles = await roles.ListAsync(cancellationToken);
            roleIds = request.RoleIds;
            check.Roles(roleIds, allRoles);
        }

        if (check.Failed)
        {
            return check.ToError();
        }

        if (!currentUser.Covers(RolePermissions.Combine(allRoles, roleIds)))
        {
            return UserAccounts.BeyondYourAccess;
        }

        if (await users.FindByEmailOrMobileAsync(sendTo, cancellationToken) is { } user)
        {
            if (kind == InvitationKind.Staff && await memberships.FindAsync(user.Id, cancellationToken) is not null)
            {
                return UserAccounts.AlreadyAdded;
            }

            if (kind == InvitationKind.TeamMember
                && await PlatformTeamService.FindProblemAsync(user, memberships, cancellationToken) is { } problem)
            {
                return problem;
            }
        }

        var now = clock.GetUtcNow();
        foreach (var earlier in (await ListOwnAsync(kind, cancellationToken)).Where(earlier => earlier.SentTo == sendTo))
        {
            await CloseAsync(earlier, cancellationToken);
        }

        var id = EntityId.New();
        var (token, hash) = SecretToken.Create(id);
        var invitation = new Invitation
        {
            Id = id,
            Kind = kind,
            Channel = channel,
            SentTo = sendTo,
            OrganizationId = OwnerOf(kind),
            RoleIds = [.. roleIds.Distinct()],
            TokenHash = hash,
            InvitedByUserId = currentUser.Id,
            SentAt = now,
            ExpiresAt = now + Lifetime,
        };
        await invitations.SaveAsync(invitation, cancellationToken);
        await messages.SendAsync(await WriteMessageAsync(invitation, token, cancellationToken), cancellationToken);
        return InvitationResponse.From(invitation);
    }

    public async Task<Result<InvitationResponse>> VoidAsync(
        InvitationKind kind, Guid invitationId, string? reason, CancellationToken cancellationToken)
    {
        if ((await ListOwnAsync(kind, cancellationToken)).SingleOrDefault(invitation => invitation.Id == invitationId) is not { } invitation)
        {
            return NotFound;
        }

        if (voiding.Apply(invitation, reason) is { } problem)
        {
            return problem;
        }

        await CloseAsync(invitation, cancellationToken);
        return InvitationResponse.From(invitation);
    }

    public async Task<Result<InvitationDetails>> FindAsync(string? token, CancellationToken cancellationToken)
    {
        if (await FindOpenAsync(token, cancellationToken) is not var (invitation, inviter))
        {
            return NoLongerValid;
        }

        var user = await users.FindByEmailOrMobileAsync(invitation.SentTo, cancellationToken);
        return new InvitationDetails(
            invitation.Kind,
            invitation.Channel,
            invitation.SentTo,
            inviter?.Name,
            GetState(user, invitation.Channel),
            NeedsOrganizationDetails: invitation.Kind == InvitationKind.Client,
            invitation.ExpiresAt);
    }

    public async Task<Result> AcceptAsync(AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        if (await FindOpenAsync(request.Token, cancellationToken) is not var (sent, _))
        {
            return NoLongerValid;
        }

        // The link may be used twice at the same moment, or withdrawn, so it is read again once its turn has come.
        using var senderTurn = await turns.WaitAsync(TurnFor.Client(sent.OrganizationId), cancellationToken);
        using var newAccountsTurn = await turns.WaitAsync(TurnFor.NewAccounts, cancellationToken);
        if (await FindOpenAsync(request.Token, cancellationToken) is not var (invitation, inviter))
        {
            return NoLongerValid;
        }

        var check = new Validation();
        var found = await users.FindByEmailOrMobileAsync(invitation.SentTo, cancellationToken);
        var (existing, accountTurn) = await users.OpenAsync(turns, found, cancellationToken);
        using var _ = accountTurn;
        var state = GetState(existing, invitation.Channel);

        // An unconfirmed account may belong to someone else whose email or number was mistyped, so receiving the
        // invitation is not enough to take it over. Whoever set it up may know its password, so that changes too.
        if (state is InvitedAccount.Unconfirmed or InvitedAccount.ConfirmedElsewhere
            && !await users.CheckPasswordAsync(passwords, existing, request.ExistingPassword, clock.GetUtcNow(), cancellationToken))
        {
            check.Add(nameof(request.ExistingPassword), "This is not the password of the account you already have.");
        }

        var user = existing ?? await ReadNewUserAsync(check, invitation, request, cancellationToken);
        if (state is InvitedAccount.New or InvitedAccount.Unconfirmed)
        {
            var password = PasswordRules.Read(check, nameof(request.Password), request.Password, user.Email);
            check.Check(password.Length == 0 || password != request.ExistingPassword, nameof(request.Password), "Choose a different password.");
            user.PasswordHash = check.Failed ? "" : passwords.Hash(password);
            user.MustChangePassword = false;
        }

        var newOrganization = invitation.Kind == InvitationKind.Client
            ? OrganizationSetup.Read(
                check,
                nameof(request.OrganizationName), request.OrganizationName,
                nameof(request.OrganizationType), request.OrganizationType,
                request.TimeZone, request.CurrencyCode)
            : null;
        if (check.Failed)
        {
            return check.ToError();
        }

        // Checked again, because things may have changed since the invitation was sent.
        if (invitation.Kind == InvitationKind.TeamMember)
        {
            if (await PlatformTeamService.FindProblemAsync(user, memberships, cancellationToken) is { } problem)
            {
                return problem;
            }

            user.PlatformRole = PlatformRole.TeamMember;
        }

        user.IsEmailConfirmed |= invitation.Channel == MessageChannel.Email;
        user.IsMobileConfirmed |= invitation.Channel == MessageChannel.Sms;

        // For staff, this keeps their details in their organization's trail and out of the platform's.
        trailActor.Use(user.Id, inviter?.Id);
        await CloseAsync(invitation, cancellationToken);
        await users.SaveAsync(user, cancellationToken);
        if (state == InvitedAccount.Unconfirmed)
        {
            await sessions.RevokeAllAsync(user.Id, exceptSessionId: null, clock.GetUtcNow(), cancellationToken);
        }

        if (newOrganization is not null)
        {
            await organizationSetup.CreateAsync(newOrganization, user.Id, cancellationToken);
        }
        else if (inviter is not null)
        {
            await JoinAsync(inviter, user.Id, invitation.RoleIds, cancellationToken);
        }

        return Result.Success;
    }

    private static (MessageChannel Channel, string SendTo) ReadDestination(Validation check, string field, string? value) =>
        value?.Contains('@') == true
            ? (MessageChannel.Email, ContactDetails.ReadEmail(check, field, value, isRequired: true)!.ToLowerInvariant())
            : (MessageChannel.Sms, ContactDetails.ReadMobile(check, field, value, isRequired: true) ?? "");

    private static InvitedAccount GetState(User? user, MessageChannel channel) => user switch
    {
        null => InvitedAccount.New,
        { IsEmailConfirmed: true } when channel == MessageChannel.Email => InvitedAccount.Confirmed,
        { IsMobileConfirmed: true } when channel == MessageChannel.Sms => InvitedAccount.Confirmed,
        { IsEmailConfirmed: true } or { IsMobileConfirmed: true } => InvitedAccount.ConfirmedElsewhere,
        _ => InvitedAccount.Unconfirmed,
    };

    /// <summary>One of email and mobile number is where the invitation went. The person fills in the other.</summary>
    private async Task<User> ReadNewUserAsync(
        Validation check, Invitation invitation, AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        var name = check.PersonName(prefix: "", request.FirstName, request.MiddleName, request.LastName);
        var (email, mobile) = (invitation.SentTo, invitation.SentTo);
        if (invitation.Channel == MessageChannel.Email)
        {
            mobile = ContactDetails.ReadMobile(check, nameof(request.MobileNumber), request.MobileNumber, isRequired: true) ?? "";
            check.Check(
                await users.FindByMobileAsync(mobile, cancellationToken) is null,
                nameof(request.MobileNumber), "Another account already uses this mobile number.");
        }
        else
        {
            email = ContactDetails.ReadEmail(check, nameof(request.Email), request.Email, isRequired: true)!.ToLowerInvariant();
            check.Check(
                await users.FindByEmailAsync(email, cancellationToken) is null,
                nameof(request.Email), "Another account already uses this email address.");
        }

        return new User { FirstName = name.First, MiddleName = name.Middle, LastName = name.Last, Email = email, MobileNumber = mobile };
    }

    /// <summary>The open invitations of this kind that the caller may see: for staff, only their own organization's.</summary>
    private Task<IReadOnlyList<Invitation>> ListOwnAsync(InvitationKind kind, CancellationToken cancellationToken) =>
        invitations.ListOpenAsync(kind, OwnerOf(kind), clock.GetUtcNow(), cancellationToken);

    private int? OwnerOf(InvitationKind kind) => kind == InvitationKind.Staff ? organization.Id : null;

    /// <summary>The invitation for a token and, for staff, the organization that sent it.</summary>
    private async Task<(Invitation Invitation, Organization? Inviter)?> FindOpenAsync(string? token, CancellationToken cancellationToken)
    {
        if (SecretToken.Read(token) is not var (id, hash)
            || await invitations.FindAsync(id, cancellationToken) is not { ClosedAt: null } invitation
            || invitation.ExpiresAt <= clock.GetUtcNow()
            || !SecretToken.Matches(hash, invitation.TokenHash))
        {
            return null;
        }

        if (invitation.OrganizationId is not { } organizationId)
        {
            return (invitation, null);
        }

        return await organizations.FindAsync(organizationId, cancellationToken) is { IsActive: true } inviter ? (invitation, inviter) : null;
    }

    private Task CloseAsync(Invitation invitation, CancellationToken cancellationToken)
    {
        invitation.ClosedAt = clock.GetUtcNow();
        return invitations.SaveAsync(invitation, cancellationToken);
    }

    /// <summary>Works in a scope of its own, because nobody is signed in to the organization yet.</summary>
    private async Task JoinAsync(Organization inviter, Guid userId, List<Guid> roleIds, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentOrganization>().Use(inviter);
        var inviterMemberships = scope.ServiceProvider.GetRequiredService<IMembershipRepository>();
        if (await inviterMemberships.FindAsync(userId, cancellationToken) is null)
        {
            await inviterMemberships.SaveAsync(
                new Membership { OrganizationId = inviter.Id, UserId = userId, RoleIds = [.. roleIds] }, cancellationToken);
        }
    }

    private async Task<OutgoingMessage> WriteMessageAsync(Invitation invitation, string token, CancellationToken cancellationToken)
    {
        var sender = (await users.FindAsync(invitation.InvitedByUserId, cancellationToken))!.FullName;
        var to = invitation.OrganizationId is { } organizationId
            ? $"join {(await organizations.FindAsync(organizationId, cancellationToken))!.Name}"
            : invitation.Kind == InvitationKind.Client ? "manage your properties online" : "join the platform team";

        // The token follows a #, so browsers never send it to a server, where it could end up in a log.
        var link = $"{settings.WebAppUrl}/invitation#token={token}";
        var text = invitation.Channel == MessageChannel.Sms
            ? $"{sender} invited you to {to}. Set up your account by {invitation.ExpiresAt:d MMM}: {link}"
            : $"""
              {sender} has invited you to {to}.

              Set up your account: {link}

              The link works once, until {invitation.ExpiresAt:d MMMM yyyy}. If you did not expect this, ignore this email.
              """;
        var subject = invitation.Channel == MessageChannel.Email ? $"{sender} has invited you to {to}" : null;
        return new OutgoingMessage(invitation.Channel, invitation.SentTo, subject, text, invitation.SentAt);
    }
}
