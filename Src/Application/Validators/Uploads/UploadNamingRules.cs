namespace FilePorter.Application.Validators.Uploads;

internal static class UploadNamingRules
{
    internal static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.Length <= 255 &&
        name is not ("." or "..") &&
        !name.Any(character => char.IsControl(character) || character is '/' or '\\');

    internal static bool IsValidTitle(string? title) =>
        title is null || title.Length <= 512 && !title.Any(char.IsControl);
}