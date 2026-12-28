# Built from the repository root, because the service needs the shared projects.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /repo

# Restoring packages first lets Docker reuse them when only the code changes.
COPY src/Crawler.Domain/Crawler.Domain.csproj src/Crawler.Domain/
COPY src/Crawler.Infrastructure/Crawler.Infrastructure.csproj src/Crawler.Infrastructure/
COPY src/Crawler.Worker/Crawler.Worker.csproj src/Crawler.Worker/
RUN dotnet restore src/Crawler.Worker

COPY src/ src/
RUN dotnet publish src/Crawler.Worker -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
# Used by the health check in docker-compose.yml.
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# A user without administrator rights, provided by the image.
USER $APP_UID
ENTRYPOINT ["dotnet", "Crawler.Worker.dll"]
