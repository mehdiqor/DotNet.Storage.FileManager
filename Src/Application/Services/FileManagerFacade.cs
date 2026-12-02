using FileManager.Application.Interfaces;
using FileManager.Application.Interfaces.Files;
using FileManager.Application.Interfaces.Uploads;

namespace FileManager.Application.Services;

internal sealed record FileManagerFacade(
    IFileUploads Uploads, IFileReader Files, IFileReferences References, IFileMaintenance Maintenance) : IFileManager;