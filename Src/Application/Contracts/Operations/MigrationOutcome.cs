namespace FileManager.Application.Contracts.Operations;

public enum MigrationOutcome
{
    Planned,
    Migrated,
    Conflict,
    VerificationFailed,
    SourceUnavailable,
    TooLarge
}