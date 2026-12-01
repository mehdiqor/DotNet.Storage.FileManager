using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace FileManager.AspNetCore;

/// <summary>Maps the authenticated host request to an SDK actor.</summary>
public interface IFileHttpActor
{
    Task<FileActor> ResolveAsync(HttpContext context, CancellationToken cancellationToken);
}

public static class FileHttpRegistration
{
    /// <summary>Includes the FileManager controllers and the host's actor resolver.</summary>
    public static IMvcBuilder AddFileManagerHttp<TActor>(this IMvcBuilder mvc)
        where TActor : class, IFileHttpActor
    {
        mvc.Services.AddScoped<IFileHttpActor, TActor>();
        return mvc.AddApplicationPart(typeof(FilesController).Assembly);
    }
}