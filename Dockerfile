# Stage 1: Build & publish .NET 10 API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY SampleVault.sln ./
COPY src/SampleVault.Domain/SampleVault.Domain.csproj src/SampleVault.Domain/
COPY src/SampleVault.Application/SampleVault.Application.csproj src/SampleVault.Application/
COPY src/SampleVault.Infrastructure/SampleVault.Infrastructure.csproj src/SampleVault.Infrastructure/
COPY src/SampleVault.Api/SampleVault.Api.csproj src/SampleVault.Api/

RUN dotnet restore src/SampleVault.Api/SampleVault.Api.csproj

COPY src/ src/
RUN dotnet publish src/SampleVault.Api/SampleVault.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# Stage 2: Runtime image with FFmpeg/FFprobe for universal audio decoding
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends ffmpeg curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data/samples \
    && chown -R $APP_UID:$APP_UID /app /data/samples

COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080
ENV AudioProcessing__FfmpegPath=ffmpeg
ENV AudioProcessing__FfprobePath=ffprobe

EXPOSE 8080
USER $APP_UID

HEALTHCHECK --interval=15s --timeout=5s --start-period=10s --retries=3 \
    CMD curl -fsS http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "SampleVault.Api.dll"]
