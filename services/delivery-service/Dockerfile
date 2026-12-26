# Build from the repository root, because the service uses the shared library.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first: packages are downloaded again only when these change.
COPY Directory.Build.props ./
COPY shared/BuildingBlocks/BuildingBlocks.csproj shared/BuildingBlocks/
COPY services/delivery-service/DeliveryService.csproj services/delivery-service/
RUN dotnet restore services/delivery-service/DeliveryService.csproj

COPY shared/ shared/
COPY services/delivery-service/ services/delivery-service/
RUN dotnet publish services/delivery-service/DeliveryService.csproj -c Release -o /app --no-restore

# The final image has only the runtime, without the SDK or the source code.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
# curl is used by the health check in docker-compose.yml.
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# Run as the unprivileged user that the base image provides.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "DeliveryService.dll"]
