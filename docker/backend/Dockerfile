FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY backend/src/InternalConnect.Api/InternalConnect.Api.csproj backend/src/InternalConnect.Api/
RUN dotnet restore backend/src/InternalConnect.Api/InternalConnect.Api.csproj
COPY backend/src/InternalConnect.Api/ backend/src/InternalConnect.Api/
RUN dotnet publish backend/src/InternalConnect.Api/InternalConnect.Api.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=40s --retries=12 CMD curl -fsS http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["dotnet", "InternalConnect.Api.dll"]
