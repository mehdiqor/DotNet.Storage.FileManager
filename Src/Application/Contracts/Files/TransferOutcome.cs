namespace FileManager.Application.Contracts.Files;

public enum TransferOutcome
{
    Transferred,
    RetainedByReference,
    Contended
}