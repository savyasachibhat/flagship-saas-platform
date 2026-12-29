# Build context is backend/ (one level up from this Dockerfile - see docker-compose.yml's
# "context: ./backend, dockerfile: src/SupportHub.Api/Dockerfile"), so every COPY path below is
# relative to backend/, not to this file's own directory.
#
# Multi-stage build - the SDK image (large, has the full compiler toolchain) only exists to
# produce a publish/ output; the final image is the much smaller ASP.NET Core runtime-only image,
# which is all a running container actually needs.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Copy the csproj first and restore before copying the rest of the source, so Docker's layer
# cache can skip the (slow) restore step on a rebuild that only touched .cs files, not .csproj.
# SupportHub.Api has no ProjectReference of its own, so only its own csproj is needed here - the
# test project is a separate, unrelated build (see backend/tests/SupportHub.Tests, not containerized).
COPY src/SupportHub.Api/SupportHub.Api.csproj src/SupportHub.Api/
RUN dotnet restore src/SupportHub.Api/SupportHub.Api.csproj

COPY src/SupportHub.Api/ src/SupportHub.Api/
RUN dotnet publish src/SupportHub.Api/SupportHub.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

# Matches docker-compose.yml's "ports: 8080:8080" mapping for this service - ASP.NET Core's own
# container default (no Kestrel URL override needed, unlike dotnet run's --urls flag used for
# local, non-containerized dev).
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "SupportHub.Api.dll"]
