# Build context is this synthetic tool directory only; never the Backend root or backup folder.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY DpPersistenceRehearsal.csproj Program.cs ./
RUN dotnet publish DpPersistenceRehearsal.csproj -c Release -o /out -p:UseAppHost=false
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out/ ./
USER 1654:1654
ENTRYPOINT ["dotnet", "DpPersistenceRehearsal.dll"]
