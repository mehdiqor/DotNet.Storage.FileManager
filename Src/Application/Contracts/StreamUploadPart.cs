namespace FilePorter.Application.Contracts;

public sealed record StreamUploadPart(Stream Content, UploadContent Upload);