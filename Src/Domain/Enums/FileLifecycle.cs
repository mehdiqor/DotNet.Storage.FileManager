namespace FilePorter.Domain.Enums;

/// <summary>Lifecycle state of the logical file.</summary>
public enum FileLifecycle
{
    Pending,
    Available,
    Deleting,
    Deleted
}