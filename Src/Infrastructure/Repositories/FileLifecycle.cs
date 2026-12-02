namespace FileManager.Infrastructure.Repositories;

/// <summary>Lifecycle state of the logical file. Cleanup prevents new references once it is claimed.</summary>
public enum FileLifecycle { Pending, Available, Deleting, Deleted }