using FileManager.Infrastructure.Repositories;

namespace FileManager.Application.Contracts.Operations;

public sealed record ObjectMigrationResult(Guid FileId, RepresentationSlot Slot, Guid SourceBlobId, MigrationOutcome Outcome);