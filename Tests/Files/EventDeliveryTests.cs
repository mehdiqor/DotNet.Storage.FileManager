using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Events;
using FileManager.Application.Services.Events;
using FileManager.Infrastructure.Repositories;
using FileManager.Persistence.Relational;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Files;

public sealed class EventDeliveryTests
{
    [Fact]
    public async Task OutboxPreservesCommitOrderAndIndependentPositionsAcrossScopes()
    {
        var received = new List<Guid>();
        var attempts = new List<Guid>();
        var shouldFail = true;
        await using var fixture = await FileSdkFixture.CreateAsync(files =>
        {
            files.AddEventHandler("recording", (_, message, _) =>
            {
                received.Add(message.Id);
                return Task.CompletedTask;
            });
            files.AddEventHandler("retrying", (_, message, _) =>
            {
                attempts.Add(message.Id);
                return shouldFail ? Task.FromException(new IOException("fixture")) : Task.CompletedTask;
            });
        }, captureEvents: true);

        await using var host = fixture.Services.CreateAsyncScope();
        var services = host.ServiceProvider;
        var id = await FileSdkFixture.UploadAsync(services.GetRequiredService<IFileManager>(), "events", [1, 2]);
        var file = Assert.IsType<FileSnapshot>(await services.GetRequiredService<IMetadataStore>().FindAsync(id));
        var connection = services.GetRequiredService<SqliteConnection>();
        await connection.OpenAsync();
        var native = services.GetRequiredService<IRelationalMetadataStore>();
        var reference = new AddReference(id, Guid.NewGuid(), file.Revision, fixture.Clock.GetUtcNow(), new HostReference("item", "1", "main"));
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            Assert.Equal(MetadataOutcome.Applied, (await native.Enlist(transaction).ApplyAsync(reference)).Outcome);
            await transaction.RollbackAsync();
        }

        Assert.Null(await services.GetRequiredService<IFileEventStore>().NextAsync(id, file.Revision, CancellationToken.None));
        for (var i = 0; i < 4; i++)
            await DispatchAsync(fixture);

        Assert.Equal(2, received.Count);
        Assert.Single(attempts);
        Assert.DoesNotContain(reference.OperationId, received);

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            Assert.Equal(MetadataOutcome.Applied, (await native.Enlist(transaction).ApplyAsync(reference)).Outcome);
            await transaction.CommitAsync();
        }

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        shouldFail = false;
        for (var i = 0; i < 4; i++)
            await DispatchAsync(fixture);

        Assert.Equal(reference.OperationId, received.Last());
        Assert.Equal(received, attempts.Skip(1));
        Assert.Equal(attempts[0], attempts[1]);
        Assert.True(await services.GetRequiredService<IFileManager>().Files.ExistsAsync(FileSdkFixture.Alice, id));
    }

    [Fact]
    public async Task TerminalDeliveryCanBeRedrivenWithTheSameEventId()
    {
        var delivered = new List<Guid>();
        var fail = true;
        await using var fixture = await FileSdkFixture.CreateAsync(files =>
            files.AddEventHandler("redrive", (_, message, _) =>
            {
                delivered.Add(message.Id);
                return fail ? Task.FromException(new IOException("fixture")) : Task.CompletedTask;
            }), captureEvents: true);
        await using var scope = fixture.Services.CreateAsyncScope();
        var id = await FileSdkFixture.UploadAsync(scope.ServiceProvider.GetRequiredService<IFileManager>(), "redrive", [1]);
        var dispatcher = scope.ServiceProvider.GetRequiredService<IFileEventDispatcher>();
        for (var i = 0; i < 8; i++)
        {
            await dispatcher.DispatchAsync();
            fixture.Clock.Advance(TimeSpan.FromHours(1));
        }

        Assert.Equal(1, (await dispatcher.DispatchAsync()).Failed);
        Assert.Equal(8, delivered.Count);
        fail = false;
        Assert.True(await dispatcher.RedriveAsync(id, "redrive"));
        Assert.Equal(1, (await dispatcher.DispatchAsync()).Delivered);
        Assert.Equal(9, delivered.Count);
        Assert.Single(delivered.Distinct());
    }

    private static async Task DispatchAsync(FileSdkFixture fixture)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IFileEventDispatcher>().DispatchAsync();
    }
}