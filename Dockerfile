# Build the API into a small runtime image.  docker build -t saas-platform-api .

# Stage 1: the SDK image compiles and publishes the app.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy only the project files first and restore. Docker caches this layer, so packages are downloaded again
# only when a .csproj changes, not on every code change.
COPY Directory.Build.props .editorconfig ./
COPY src/SaaSPlatform.Core/SaaSPlatform.Core.csproj src/SaaSPlatform.Core/
COPY src/SaaSPlatform.Infrastructure/SaaSPlatform.Infrastructure.csproj src/SaaSPlatform.Infrastructure/
COPY src/SaaSPlatform.Api/SaaSPlatform.Api.csproj src/SaaSPlatform.Api/
RUN dotnet restore src/SaaSPlatform.Api/SaaSPlatform.Api.csproj

COPY src/ src/
RUN dotnet publish src/SaaSPlatform.Api/SaaSPlatform.Api.csproj -c Release --no-restore -o /app

# Stage 2: the runtime image has no SDK, so it is much smaller and has less to attack.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .

# Do not run as root. APP_UID is a non-root user that the Microsoft base image provides.
USER $APP_UID

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "SaaSPlatform.Api.dll"]
