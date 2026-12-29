namespace PropertyManagement.Models;

/// <summary>A record was saved by someone else between reading it and saving it here, so this save would undo theirs.</summary>
public sealed class ChangedMeanwhileException : Exception;
