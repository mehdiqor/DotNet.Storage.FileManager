using System.Text.Json.Serialization;
using FilePorter.Application.Contracts;

namespace FilePorter.Domain.Entities;

public sealed record Representation
{
    [JsonConstructor]
    private Representation() { }

    public Guid Id { get; init; }
    public string Store { get; init; } = "";
    public string Key { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string MediaType { get; init; } = "";
    public StoredObject Object { get; init; } = new(0, null);
    public string? Name { get; init; }
    public string? Title { get; init; }
    public BlobScan? Scan { get; init; }
    public DateTimeOffset? ScanDue { get; init; }
    public int ScanAttempts { get; init; }
    public Guid? ScanLease { get; init; }

    public static Representation Create(
        Guid id,
        string store,
        string key,
        string sha256,
        string mediaType,
        StoredObject stored,
        string? name,
        string? title,
        BlobScan? scan,
        DateTimeOffset? scanDue) =>
        new()
        {
            Id = id,
            Store = store,
            Key = key,
            Sha256 = sha256,
            MediaType = mediaType,
            Object = stored,
            Name = name,
            Title = title,
            Scan = scan,
            ScanDue = scanDue
        };
}