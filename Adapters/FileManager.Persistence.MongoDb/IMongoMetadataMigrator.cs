namespace FileManager.Persistence.MongoDb;

public interface IMongoMetadataMigrator
{
    /// <summary>Creates or reconciles catalog indexes. Run before serving metadata requests.</summary>
    Task MigrateAsync(CancellationToken cancellationToken = default);
}