# Stage 1: Build the Blazor Client Application
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Install Python for AOT compilation
RUN apt-get update && apt-get install -y python3 python3-pip && ln -s /usr/bin/python3 /usr/bin/python

# Copy the project files and restore dependencies
COPY ["src/Rota.PortalApp/Rota.PortalApp.csproj", "src/Rota.PortalApp/"]
COPY ["src/Rota.UiKit/Rota.UiKit.csproj", "src/Rota.UiKit/"]
RUN dotnet restore "src/Rota.PortalApp/Rota.PortalApp.csproj"

# Install wasm-tools for AOT
RUN dotnet workload install wasm-tools --skip-manifest-update
RUN dotnet workload update

# Copy the entire source code and build the application in Release mode
COPY . .
RUN dotnet publish "src/Rota.PortalApp/Rota.PortalApp.csproj" -c Release -o /app/publish -p:DefineConstants=STANDALONE

# Stage 2: Serve the Blazor Client Application using Nginx
FROM nginx:alpine AS final
WORKDIR /usr/share/nginx/html

# Clean the default nginx content
RUN rm -rf ./*

# Copy the build output from the previous stage
COPY --from=build /app/publish/wwwroot .

# Configure Nginx
COPY src/Rota.PortalApp/nginx.conf /etc/nginx/nginx.conf

# ROTA_API_BASE_URL verilirse açılışta appsettings.json içindeki API adresini değiştirir.
COPY --chmod=755 docker/configure-wasm.sh /docker-entrypoint.d/40-rota-config.sh

# Dokploy/Traefik gibi reverse proxy'ler varsayılan olarak 8080'e bağlanır — gerçek TLS
# sonlandırma reverse proxy tarafında yapılır, container düz HTTP sunar.
EXPOSE 8080

# Start Nginx
CMD ["nginx", "-g", "daemon off;"]