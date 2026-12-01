using FileManager.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests;

public sealed class PackageBoundaryTests
{
    [Fact]
    public void CoreDoesNotReferenceAnApplicationFrameworkOrProvider()
    {
        var references = typeof(IFileManager).Assembly.GetReferencedAssemblies();
        Assert.All(references, reference => Assert.True(
            reference.Name is "Microsoft.Extensions.DependencyInjection.Abstractions" ||
            (reference.Name?.StartsWith("System.", StringComparison.Ordinal) ?? false),
            reference.FullName));
    }

    [Fact]
    public void CompatibilityRegistrationResolvesThePublicFacade()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["FileManager:DefaultProvider"] = "S3",
                ["Database:Provider"] = "SqLite",
                ["Database:ConnectionString"] = "Data Source=:memory:",
                ["Storage:S3:AccessKey"] = "test",
                ["Storage:S3:SecretKey"] = "test"
            }).Build();
        using var services = new ServiceCollection().AddFileManager(configuration).BuildServiceProvider();
        using var scope = services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IFileManager>());
    }
}