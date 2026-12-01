using FileManager.Application.Interfaces;
using FileManager.Storage.S3;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddFileManagerS3(builder.Configuration.GetSection("FileManager:S3"));

var app = builder.Build();
app.MapGet("/health", () => TypedResults.Ok())
    .WithSummary("Check that the sample host is running.")
    .WithDescription("Reports the host process health.")
    .Produces(StatusCodes.Status200OK);
app.MapGet("/health/storage", async (IObjectStorage storage, CancellationToken cancellationToken) =>
        await storage.HealthAsync(cancellationToken)
            ? Results.Ok()
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable))
    .WithSummary("Check object storage health.")
    .WithDescription("Checks whether the configured S3 bucket is reachable.")
    .Produces(StatusCodes.Status200OK)
    .Produces(StatusCodes.Status503ServiceUnavailable);
app.Run();