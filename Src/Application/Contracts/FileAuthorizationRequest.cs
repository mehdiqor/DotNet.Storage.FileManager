using FilePorter.Domain.Enums;

namespace FilePorter.Application.Contracts;

public sealed record FileAuthorizationRequest(
    FileActor Actor,
    FilePermission Permission,
    string OwnerScope,
    Guid? FileId = null,
    string? Purpose = null);