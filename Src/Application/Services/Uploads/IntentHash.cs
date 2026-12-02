using System.Security.Cryptography;
using System.Text.Json;

namespace FileManager.Application.Services.Uploads;

internal static class IntentHash
{
    internal static string Compute<T>(T intent) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(intent)));
}