using Xunit;

namespace FileManager.Tests;

public sealed class PackageBoundaryTests
{
    [Fact]
    public void CoreDoesNotReferenceAnApplicationFrameworkOrProvider()
    {
        var references = typeof(FileManagerRegistration).Assembly.GetReferencedAssemblies();
        Assert.All(references, reference => Assert.True(
            reference.Name is "Microsoft.Extensions.DependencyInjection.Abstractions" or
                "Microsoft.Extensions.Logging.Abstractions" or "Microsoft.Extensions.Hosting.Abstractions" or "FluentValidation" ||
            (reference.Name?.StartsWith("System.", StringComparison.Ordinal) ?? false),
            reference.FullName));
    }
}