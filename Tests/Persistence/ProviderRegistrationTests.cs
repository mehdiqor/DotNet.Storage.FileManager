using FileManager.Application.Interfaces;
using FileManager.Persistence;
using FileManager.Storage.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Persistence;

public sealed class ProviderRegistrationTests
{
    [Fact]
    public async Task IndependentAdapterConformsThroughDi()
    {
        var services = new ServiceCollection().AddSingleton<ExampleMetadataDatabase>();
        await using var provider = services.AddFileManager(files => files.UseMetadata<ExampleMetadataStore>()
            .UseS3(StorageConfiguration())).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        await MetadataConformance.VerifyVersioningAsync(provider);
        await MetadataConformance.VerifyCleanupRaceAsync(provider);
        await MetadataConformance.VerifyPaginationAsync(provider);

        Assert.NotNull(provider.GetRequiredService<IObjectStorage>());
    }

    [Fact]
    public void MissingAndConflictingProvidersFailAtRegistration()
    {
        var services = new ServiceCollection().AddSingleton<ExampleMetadataDatabase>();

        Assert.Contains("metadata", Assert.Throws<InvalidOperationException>(
            () => services.AddFileManager(files => files.UseS3(StorageConfiguration()))).Message);
        Assert.Single(services);

        Assert.Contains("object storage", Assert.Throws<InvalidOperationException>(
            () => services.AddFileManager(files => files.UseMetadata<ExampleMetadataStore>())).Message);

        Assert.Contains("metadata", Assert.Throws<InvalidOperationException>(() => services.AddFileManager(files =>
            files.UseMetadata<ExampleMetadataStore>().UseMetadata<ExampleMetadataStore>().UseS3(StorageConfiguration()))).Message);
        Assert.Single(services);
    }

    private static IConfiguration StorageConfiguration() => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["AccessKey"] = "test", ["SecretKey"] = "test" }).Build();
}