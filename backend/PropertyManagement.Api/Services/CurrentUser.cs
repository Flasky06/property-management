namespace PropertyManagement.Services;

/// <summary>The signed-in user making this request.</summary>
public interface ICurrentUser
{
    Guid Id { get; }

    Guid SessionId { get; }

    IReadOnlyCollection<string> Permissions { get; }
}

public sealed class CurrentUser : ICurrentUser
{
    private Access? _access;

    public Guid Id => Access.UserId;

    public Guid SessionId => Access.SessionId;

    public IReadOnlyCollection<string> Permissions => Access.Permissions;

    private Access Access => _access ?? throw new InvalidOperationException("Nobody is signed in.");

    public void Use(Access access) => _access = access;
}
