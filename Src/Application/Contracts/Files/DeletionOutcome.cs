namespace FileManager.Application.Contracts.Files;

public enum DeletionOutcome
{
    Scheduled,
    RetainedByReference,
    Missing,
    Contended
}