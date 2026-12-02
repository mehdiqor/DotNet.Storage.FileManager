using FileManager.Infrastructure.Repositories;
using MongoDB.Driver;

namespace FileManager.Persistence.MongoDb;

public interface IMongoMetadataStore : IMetadataStore
{
    /// <summary>Binds to an active session from the registered client. The host owns transaction retry and disposal.</summary>
    Task<IMetadataStore> EnlistAsync(IClientSessionHandle session, CancellationToken cancellationToken = default);
}