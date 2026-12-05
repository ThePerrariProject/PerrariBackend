# syntax=docker/dockerfile:1

# ---------- Etapa 1: compilar ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Se copian primero los .csproj para que Docker reutilice la cache de restore
COPY src/Perrari.Domain/Perrari.Domain.csproj src/Perrari.Domain/
COPY src/Perrari.Application/Perrari.Application.csproj src/Perrari.Application/
COPY src/Perrari.Infrastructure/Perrari.Infrastructure.csproj src/Perrari.Infrastructure/
COPY src/Perrari.Api/Perrari.Api.csproj src/Perrari.Api/
RUN dotnet restore src/Perrari.Api/Perrari.Api.csproj

COPY src/ src/
RUN dotnet publish src/Perrari.Api/Perrari.Api.csproj -c Release -o /app/publish --no-restore

# ---------- Etapa 2: ejecutar ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Detras del proxy de Railway: toma la IP y el esquema reales de X-Forwarded-For / X-Forwarded-Proto
ENV ASPNETCORE_FORWARDEDHEADERS_ENABLED=true

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Perrari.Api.dll"]
