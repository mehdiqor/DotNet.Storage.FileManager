namespace FileManager.Application.Contracts;

/// <summary>Actor information supplied by the host after authentication.</summary>
public sealed record FileActor(string Subject, string OwnerScope);