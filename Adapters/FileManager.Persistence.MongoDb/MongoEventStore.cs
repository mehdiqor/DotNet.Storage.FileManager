using FileManager.Events;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace FileManager.Persistence.MongoDb;

internal sealed record EventPosition([property: BsonId] string Id, long Revision, string Payload);

internal sealed class MongoEventStore(MongoCatalog catalog) : IFileEventStore
{
    public async Task<MetadataEvent?> NextAsync(Guid fileId, long after, CancellationToken cancellationToken)
    {
        var id = MongoCatalog.Key(fileId);
        var row = await catalog.Events.Find(value => value.FileId == id && value.Sequence > after)
            .SortBy(value => value.Sequence).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : MongoCatalog.Read<MetadataEvent>(row.Payload) with { Sequence = row.Sequence };
    }

    public async Task<EventCheckpoint> GetAsync(Guid fileId, string subscriber, CancellationToken cancellationToken)
    {
        var id = Position(fileId, subscriber);
        var row = await catalog.EventPositions.Find(value => value.Id == id).FirstOrDefaultAsync(cancellationToken);
        return row is null ? EventCheckpoint.Initial : MongoCatalog.Read<EventCheckpoint>(row.Payload);
    }

    public async Task<bool> CompareExchangeAsync(Guid fileId, string subscriber, EventCheckpoint expected,
        EventCheckpoint next, CancellationToken cancellationToken)
    {
        var id = Position(fileId, subscriber);
        var document = new EventPosition(id, next.Revision, MongoCatalog.Write(next));
        try
        {
            if (expected.Revision == 0)
            {
                await catalog.EventPositions.InsertOneAsync(document, cancellationToken: cancellationToken);
                return true;
            }

            var result = await catalog.EventPositions.ReplaceOneAsync(row => row.Id == id && row.Revision == expected.Revision,
                document, cancellationToken: cancellationToken);
            return result.MatchedCount == 1;
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task PruneAsync(Guid fileId, long through, DateTimeOffset before, CancellationToken cancellationToken)
    {
        var id = MongoCatalog.Key(fileId);
        var ticks = before.UtcTicks;
        await catalog.Events.DeleteManyAsync(value => value.FileId == id && value.Sequence <= through && value.Due < ticks,
            cancellationToken);
    }

    private static string Position(Guid fileId, string subscriber) =>
        MetadataTransitions.UploadKey(fileId.ToString("N"), subscriber);
}