using FileManager.Application.Services.Files;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace FileManager.AspNetCore.Framework.Utilities;

internal sealed class FileDownloadResult(FileDownload download) : IActionResult
{
    public async Task ExecuteResultAsync(ActionContext context)
    {
        await using var owned = download;
        var http = context.HttpContext;
        var response = http.Response;

        response.StatusCode = download.Range is null ? StatusCodes.Status200OK : StatusCodes.Status206PartialContent;
        response.ContentType = download.MediaType;
        response.ContentLength = download.ContentLength;
        response.Headers.AcceptRanges = "bytes";
        response.Headers.CacheControl = "private, no-store";
        response.Headers.XContentTypeOptions = "nosniff";
        if (download.Range is { } bytes)
            response.Headers.ContentRange = $"bytes {bytes.Start}-{bytes.End}/{download.TotalLength}";

        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(download.Name);
        response.Headers.ContentDisposition = disposition.ToString();

        await download.Content.CopyToAsync(response.Body, http.RequestAborted);
    }
}