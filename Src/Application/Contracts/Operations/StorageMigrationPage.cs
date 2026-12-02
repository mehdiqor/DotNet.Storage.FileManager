namespace FileManager.Application.Contracts.Operations;

public sealed record StorageMigrationPage(Guid? Cursor, IReadOnlyList<ObjectMigrationResult> Objects);