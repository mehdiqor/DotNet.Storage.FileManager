using FileManager;
using FileManager.Events;
using FileManager.Persistence.Relational;
using FileManager.Persistence.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args.Where(arg => arg != "--verify").ToArray());
var observed = new HashSet<Guid>();

builder.Services.AddFileManager(files =>
{
    AdoptionScenario.Configure(files);
    files.UseSqlite(Environment.GetEnvironmentVariable("FM_DATABASE") ?? "Data Source=worker.sqlite",
            new RelationalMetadataOptions(CaptureEvents: true))
        .AddEventHandler("adoption-audit", (_, message, _) =>
        {
            observed.Add(message.Id);
            Console.WriteLine($"Audit {message.Kind} {message.FileId:D} {message.Sequence}");
            return Task.CompletedTask;
        });

    if (!args.Contains("--verify"))
        files.EnableHostedEventDelivery();
});

using var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<IRelationalMetadataMigrator>().MigrateAsync();
    if (args.Contains("--verify"))
    {
        var services = scope.ServiceProvider;
        await AdoptionScenario.RunAsync(services);
        var dispatcher = services.GetRequiredService<IFileEventDispatcher>();
        await dispatcher.DispatchAsync();
        if (observed.Count == 0)
            throw new InvalidOperationException("No lifecycle events reached the subscriber.");

        return;
    }
}

await app.RunAsync();