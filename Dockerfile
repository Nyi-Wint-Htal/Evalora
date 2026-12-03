# syntax=docker/dockerfile:1
# Evalora — container image for Render (free web service).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Evalora/Evalora.csproj Evalora/
RUN dotnet restore Evalora/Evalora.csproj
COPY Evalora/ Evalora/
RUN dotnet publish Evalora/Evalora.csproj -c Release -o /app/publish \
    --no-restore /p:UseAppHost=false

# chiseled-extra: minimal, runs as a non-root user, and includes ICU
# (en-GB formatting) and tzdata (TZ=Asia/Bangkok) that the app needs.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS final
WORKDIR /app
COPY --from=build /app/publish .
# Public CA certificate for Supabase (download from the Supabase dashboard
# and commit it as deploy/supabase-ca.crt). It is not a secret.
COPY deploy/ /app/certs/
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTPS_PORT=443 \
    DOTNET_gcServer=0 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
ENTRYPOINT ["dotnet", "Evalora.dll"]
