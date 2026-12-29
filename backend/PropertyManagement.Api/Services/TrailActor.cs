namespace PropertyManagement.Services;

/// <summary>Who is making the current request, for the trail. Work done in a scope of its own still knows.</summary>
public sealed class TrailActor
{
    private readonly AsyncLocal<Who?> _current = new();

    public Guid? UserId => _current.Value?.UserId;

    public int? OrganizationId => _current.Value?.OrganizationId;

    /// <summary>Call before anything else in a request. What is set later in the request is then seen everywhere in it.</summary>
    public void Begin() => _current.Value = new Who();

    public void Use(Guid userId, int? organizationId)
    {
        var who = _current.Value ??= new Who();
        (who.UserId, who.OrganizationId) = (userId, organizationId);
    }

    private sealed class Who
    {
        public Guid? UserId { get; set; }

        public int? OrganizationId { get; set; }
    }
}
