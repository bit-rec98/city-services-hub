# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copiar archivos de proyecto
COPY ["src/Services/Notifications/Notifications.API/Notifications.API.csproj", "src/Services/Notifications/Notifications.API/"]
COPY ["src/Services/Notifications/Notifications.Application/Notifications.Application.csproj", "src/Services/Notifications/Notifications.Application/"]
COPY ["src/Services/Notifications/Notifications.Domain/Notifications.Domain.csproj", "src/Services/Notifications/Notifications.Domain/"]
COPY ["src/Services/Notifications/Notifications.Infrastructure/Notifications.Infrastructure.csproj", "src/Services/Notifications/Notifications.Infrastructure/"]
COPY ["src/BuildingBlocks/Common/Common.csproj", "src/BuildingBlocks/Common/"]
COPY ["src/BuildingBlocks/Logging/Logging.csproj", "src/BuildingBlocks/Logging/"]
COPY ["src/BuildingBlocks/Security/Security.csproj", "src/BuildingBlocks/Security/"]
COPY ["src/BuildingBlocks/EventBus/EventBus.csproj", "src/BuildingBlocks/EventBus/"]

# Restaurar dependencias
RUN dotnet restore "src/Services/Notifications/Notifications.API/Notifications.API.csproj"

# Copiar código fuente
COPY . .

# Build
WORKDIR "/src/src/Services/Notifications/Notifications.API"
RUN dotnet build "Notifications.API.csproj" -c Release -o /app/build

# Publish stage
FROM build AS publish
RUN dotnet publish "Notifications.API.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Final stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Crear usuario no-root para seguridad
RUN adduser --disabled-password --gecos "" appuser && chown -R appuser /app
USER appuser

COPY --from=publish /app/publish .

EXPOSE 80
EXPOSE 443

ENTRYPOINT ["dotnet", "Notifications.API.dll"]
