# SafeSpotAPI container image (multi-stage, runs as the non-root "app" user of the .NET images).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY SafeSpotAPI/SafeSpotAPI.csproj SafeSpotAPI/
RUN dotnet restore SafeSpotAPI/SafeSpotAPI.csproj
COPY SafeSpotAPI/ SafeSpotAPI/
RUN dotnet publish SafeSpotAPI/SafeSpotAPI.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# App_Data holds uploads, data-protection keys and (with SQLite) the database: mount a volume on it.
RUN mkdir -p /app/App_Data && chown -R $APP_UID /app/App_Data
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "SafeSpotAPI.dll"]
