namespace PropertyManagement.Models;

/// <summary>What a request was answered, kept for a day so that sending it again gives the same answer and does nothing twice.</summary>
/// <param name="Fingerprint">Tells whether a later request with the same key is really the same request.</param>
public sealed record SavedAnswer(string Fingerprint, int Status, string Json, string? Location, DateTimeOffset SavedAt);
