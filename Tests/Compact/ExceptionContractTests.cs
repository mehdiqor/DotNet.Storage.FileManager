using FileManager.Persistence.Sqlite.Framework.Extensions;
using FilePorter.Domain.Exceptions;
using FilePorter.Framework.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FileManager.Tests.Compact;

public sealed class ExceptionContractTests
{
    [Fact]
    public void Missing_provider_registration_uses_the_package_base_exception()
    {
        var services = new ServiceCollection();

        var error = Assert.ThrowsAny<FilePorterException>(() => services.AddFilePorter(_ => { }));

        Assert.IsType<FilePorterConfigurationException>(error);
        Assert.Equal(FileError.InvalidConfiguration, error.Code);
        Assert.Empty(services);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Data Source=:memory:")]
    [InlineData("invalid connection string")]
    public void Invalid_adapter_settings_keep_the_parameter_name(string connectionString)
    {
        var services = new ServiceCollection();

        var error = Assert.Throws<FilePorterConfigurationException>(() =>
            services.AddFilePorter(builder => builder.UseSqlite(connectionString)));

        Assert.Equal(FileError.InvalidConfiguration, error.Code);
        Assert.Equal("connectionString", error.ParamName);
        if (connectionString == "invalid connection string")
            Assert.NotNull(error.InnerException);
    }

    [Fact]
    public async Task Initializing_without_registration_uses_the_package_base_exception()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();

        var error = await Assert.ThrowsAnyAsync<FilePorterException>(() => provider.InitializeFilePorterAsync());

        Assert.IsType<FilePorterConfigurationException>(error);
        Assert.Equal(FileError.InvalidConfiguration, error.Code);
    }
}