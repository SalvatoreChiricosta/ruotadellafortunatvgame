# syntax=docker/dockerfile:1

# --- Build: SDK completo, solo in questa fase. Il risultato è lo stesso per ogni architettura ---
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Prima solo i progetti: il restore resta in cache finché le dipendenze non cambiano
COPY src/Ruota.Engine/Ruota.Engine.csproj src/Ruota.Engine/
COPY src/Ruota.Web/Ruota.Web.csproj src/Ruota.Web/
RUN dotnet restore src/Ruota.Web

COPY Directory.Build.props .
COPY frasi/ frasi/
COPY src/ src/
RUN dotnet publish src/Ruota.Web -c Release -o /app --no-restore -p:DebugType=none -p:UseAppHost=false

# --- Runtime: immagine chiseled (niente shell né package manager, utente non root) ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .

EXPOSE 8090/tcp
# Nell'immagine non c'è curl: è il programma stesso a interrogare il server
HEALTHCHECK --interval=60s --timeout=10s --start-period=20s --start-interval=2s CMD ["dotnet", "Ruota.Web.dll", "--health", "http://127.0.0.1:8090/health"]
ENTRYPOINT ["dotnet", "Ruota.Web.dll"]
