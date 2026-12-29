namespace PropertyManagement.Services;

public interface IPasswordHasher
{
    string Hash(string password);

    /// <param name="hash">Null when there is no such user. It takes as long as a real check, so timing gives nothing away.</param>
    bool Verify(string? hash, string password);
}

internal static class PasswordRules
{
    private const int MinLength = 12;
    private const int MaxLength = 128;

    /// <summary>Length matters more than mixing symbols, so length is all that is required.</summary>
    public static string Read(Validation check, string field, string? password, string? email)
    {
        check.Check(
            password is { Length: >= MinLength and <= MaxLength },
            field, $"Use {MinLength} to {MaxLength} characters. A short sentence works well.");
        check.Check(
            string.IsNullOrEmpty(email) || !string.Equals(password, email, StringComparison.OrdinalIgnoreCase),
            field, "The password cannot be the email address.");
        return password ?? "";
    }
}
