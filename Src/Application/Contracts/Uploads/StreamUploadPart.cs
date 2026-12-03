namespace FilePorter.Application.Contracts.Uploads;

public sealed record StreamUploadPart(Stream Content, UploadContent Upload);