namespace FileManager.Application.Contracts.Events;

public sealed record EventDeliveryReport(Guid? Cursor, int Delivered, int Failed, int Pending, TimeSpan? OldestAge);