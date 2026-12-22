FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
# Npgsql'in GSSAPI/Kerberos handshake kodu bu native kütüphaneyi arıyor — Kerberos auth
# kullanılmasa bile eksikse "libgssapi_krb5.so.2: cannot open shared object file" hatasıyla çöker.
# Resmi aspnet runtime imajından kaldırıldığı için elle kurulması gerekiyor.
#
# libfontconfig1: izahname PDF'i sayfa görüntüsüne çeviren PDFtoImage/SkiaSharp bu native kütüphaneyi
# arar; eksikse "Unable to load shared library 'libSkiaSharp'" hatasıyla PDF render çöker.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 libfontconfig1 \
    && rm -rf /var/lib/apt/lists/*
    
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["src/Rota.Api/Rota.Api.csproj", "src/Rota.Api/"]
COPY ["src/Rota.ServiceDefaults/Rota.ServiceDefaults.csproj", "src/Rota.ServiceDefaults/"]
COPY ["src/Migrators/Migrators.PostgreSQL/Migrators.PostgreSQL.csproj", "src/Migrators/Migrators.PostgreSQL/"]
COPY ["src/Rota.Infrastructure/Rota.Infrastructure.csproj", "src/Rota.Infrastructure/"]
COPY ["src/Rota.Application/Rota.Application.csproj", "src/Rota.Application/"]
COPY ["src/Rota.Domain/Rota.Domain.csproj", "src/Rota.Domain/"]
RUN dotnet restore "src/Rota.Api/Rota.Api.csproj"
COPY . .
WORKDIR "/src/src/Rota.Api"
RUN dotnet build "./Rota.Api.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Rota.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Rota.Api.dll"]
