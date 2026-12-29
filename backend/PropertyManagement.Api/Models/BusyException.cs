namespace PropertyManagement.Models;

/// <summary>A change waited too long for others to be saved, and was given up before it changed anything.</summary>
public sealed class BusyException : Exception;
