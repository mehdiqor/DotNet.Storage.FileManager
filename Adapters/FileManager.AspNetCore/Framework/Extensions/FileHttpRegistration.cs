using FileManager.Application.Interfaces.Files;
using FileManager.AspNetCore.Application.Interfaces;
using FileManager.AspNetCore.Framework.Controllers;
using FileManager.AspNetCore.Framework.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FileManager.AspNetCore.Framework.Extensions;

public static class FileHttpRegistration
{
    /// <summary>Includes the FileManager controllers and the host's actor resolver.</summary>
    public static IMvcBuilder AddFileManagerHttp<TActor>(this IMvcBuilder mvc)
        where TActor : class, IFileHttpActor
    {
        mvc.Services.AddScoped<IFileHttpActor, TActor>();
        mvc.Services.AddHttpContextAccessor();
        mvc.Services.TryAddSingleton<IFileLinkResolver, HttpFileLinkResolver>();
        return mvc.AddApplicationPart(typeof(FilesController).Assembly);
    }
}