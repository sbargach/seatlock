# Two images from one Dockerfile:
#   docker build -t seatlock-api .                              the API (last stage, the default)
#   docker build --target migrator -t seatlock-migrator .       brings the database up to date, then exits
#
# Both build with the full SDK and run on a chiseled runtime image (no shell, runs as a non-root user).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, so this layer stays cached as long as the project file doesn't change.
COPY global.json Directory.Build.props ./
COPY src/Seatlock.Api/Seatlock.Api.csproj src/Seatlock.Api/
RUN dotnet restore src/Seatlock.Api/Seatlock.Api.csproj

COPY src/ src/
RUN dotnet publish src/Seatlock.Api/Seatlock.Api.csproj -c Release -o /app --no-restore

# A migration bundle: one executable with all migrations in it. It reads the connection string the
# same way the API does (ConnectionStrings__Seatlock), so a deploy only has to set one secret.
FROM build AS bundle
COPY .config/ .config/
RUN dotnet tool restore \
 && dotnet ef migrations bundle --project src/Seatlock.Api --configuration Release --output /bundle/efbundle

# The "extra" variant, because plain chiseled has no ICU: .NET then runs in globalization invariant
# mode, and SqlClient refuses to open a connection in that mode. It also brings time zone data.
# The bundle contains the API assembly, so it needs the ASP.NET runtime as well.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS migrator
WORKDIR /migrator
COPY --from=bundle /bundle/efbundle .
ENTRYPOINT ["./efbundle"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS api
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "Seatlock.Api.dll"]
