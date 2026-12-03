namespace FilePorter.Application.Contracts;

public readonly record struct ObjectRange(long Start, long End)
{
    public long Length => checked(End - Start + 1);

    internal bool Fits(long length) => Start >= 0 && End >= Start && End < length;
}