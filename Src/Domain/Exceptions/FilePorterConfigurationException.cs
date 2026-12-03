using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace FilePorter.Domain.Exceptions;

/// <summary>Invalid SDK registration, provider settings, or provider factories.</summary>
public sealed class FilePorterConfigurationException(
    string message,
    string? paramName = null,
    Exception? innerException = null) : FilePorterException(FileError.InvalidConfiguration, message, innerException)
{
    public string? ParamName { get; } = paramName;

    public static void ThrowIfNull(
        [NotNull] object? value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (value is null)
            throw new FilePorterConfigurationException("A configuration value is required.", paramName);
    }

    public static void ThrowIfNullOrWhiteSpace(
        [NotNull] string? value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new FilePorterConfigurationException("A non-empty configuration value is required.", paramName);
    }
}