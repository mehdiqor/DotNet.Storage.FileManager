namespace FileManager.Application.Contracts;

public readonly record struct ObjectRange(long Start, long End)
{
    public long Length => checked(End - Start + 1);
}