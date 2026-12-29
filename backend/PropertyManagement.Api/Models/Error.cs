namespace PropertyManagement.Models;

public enum ErrorKind
{
    /// <summary>The request itself is wrong. See <see cref="Error.Fields"/>.</summary>
    Validation,
    NotAuthenticated,
    Forbidden,
    NotFound,
    /// <summary>The request is well formed but the current data does not allow it.</summary>
    Conflict,
}

/// <param name="Code">Stable, for programs to test. Never changes once released.</param>
/// <param name="Message">For people to read.</param>
/// <param name="Fields">For validation errors: messages for each field.</param>
public sealed record Error(
    ErrorKind Kind,
    string Code,
    string Message,
    IReadOnlyDictionary<string, string[]>? Fields = null)
{
    public static Error NotFound(string code, string message) => new(ErrorKind.NotFound, code, message);

    public static Error NotAuthenticated(string code, string message) => new(ErrorKind.NotAuthenticated, code, message);

    public static Error Forbidden(string code, string message) => new(ErrorKind.Forbidden, code, message);

    public static Error Conflict(string code, string message) => new(ErrorKind.Conflict, code, message);
}
