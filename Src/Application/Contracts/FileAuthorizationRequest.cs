using FileManager.Domain.Enums;

namespace FileManager.Application.Contracts;

public sealed record FileAuthorizationRequest(
    FileActor Actor,
    FilePermission Permission,
    string OwnerScope,
    Guid? FileId = null,
    string? Purpose = null,
    string? DestinationScope = null);