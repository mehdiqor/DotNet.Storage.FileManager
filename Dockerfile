FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props FilePorter.Version.props README.md LICENSE ./
COPY Src/FileManager.csproj Src/
COPY Adapters/FileManager.Storage.S3/FileManager.Storage.S3.csproj Adapters/FileManager.Storage.S3/
COPY Samples/FileManager.Sample/FileManager.Sample.csproj Samples/FileManager.Sample/
ARG NUGET_SOURCE=https://api.nuget.org/v3/index.json
RUN dotnet restore Samples/FileManager.Sample/FileManager.Sample.csproj --source "$NUGET_SOURCE"
COPY Src/ Src/
COPY Adapters/FileManager.Storage.S3/ Adapters/FileManager.Storage.S3/
COPY Samples/FileManager.Sample/ Samples/FileManager.Sample/
RUN dotnet publish Samples/FileManager.Sample/FileManager.Sample.csproj --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FileManager.Sample.dll"]