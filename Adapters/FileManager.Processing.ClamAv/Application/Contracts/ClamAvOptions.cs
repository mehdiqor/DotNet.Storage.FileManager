namespace FileManager.Processing.ClamAv.Application.Contracts;

public sealed class ClamAvOptions
{
    public string Server { get; set; } = "localhost";
    public int Port { get; set; } = 3310;
    public long MaxFileSizeBytes { get; set; } = 104_857_600;
    public int ScanTimeoutSeconds { get; set; } = 60;
    public int ConnectionTimeoutSeconds { get; set; } = 10;
}