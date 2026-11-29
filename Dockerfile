# Build with the full SDK, run on a chiseled runtime image (no shell, runs as a non-root user).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, so this layer stays cached as long as the project file doesn't change.
COPY global.json Directory.Build.props ./
COPY src/Seatlock.Api/Seatlock.Api.csproj src/Seatlock.Api/
RUN dotnet restore src/Seatlock.Api/Seatlock.Api.csproj

COPY src/ src/
RUN dotnet publish src/Seatlock.Api/Seatlock.Api.csproj -c Release -o /app --no-restore

# The "extra" variant, because plain chiseled has no ICU: .NET then runs in globalization invariant
# mode, and SqlClient refuses to open a connection in that mode. It also brings time zone data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "Seatlock.Api.dll"]
