# syntax=docker/dockerfile:1
#
# Ignixa openEHR server (src/Application/Ignixa.OpenEhr.Web), multi-stage build.
#
# Build context is the REPOSITORY ROOT, not deploy/:
#   docker build -f deploy/Dockerfile -t ignixa-openehr:local .
# The ignore rules for this build are in deploy/Dockerfile.dockerignore (BuildKit reads <Dockerfile>.dockerignore).
#
# Base images are pinned by tag (the 11.0 floating tag, which follows the latest .NET 11 servicing release), not by
# digest, so a rebuild picks up runtime security patches. Pin a digest in your own pipeline if you need bit-for-bit
# reproducible bases.

ARG DOTNET_TAG=11.0

# ---- build ------------------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_TAG} AS build
WORKDIR /src

# NuGet feed used for restore. Override when api.nuget.org is not reachable from the build container, for example
# --build-arg NUGET_SOURCE=https://my-proxy.example/nuget/v3/index.json (see deploy/README.md).
ARG NUGET_SOURCE=https://api.nuget.org/v3/index.json

# Layer 1: repository-wide build policy and the project files in the Web project's dependency closure. Restore only
# re-runs when one of these changes. Keep the list in step with the ProjectReferences of
# src/Application/Ignixa.OpenEhr.Web/Ignixa.OpenEhr.Web.csproj (a missing project fails the build loudly).
COPY global.json Directory.Build.props Directory.Packages.props stylecop.json .editorconfig ./
COPY src/Application/Ignixa.OpenEhr.Web/Ignixa.OpenEhr.Web.csproj src/Application/Ignixa.OpenEhr.Web/
COPY src/Application/Ignixa.OpenEhr.Api/Ignixa.OpenEhr.Api.csproj src/Application/Ignixa.OpenEhr.Api/
COPY src/Application/Ignixa.OpenEhr.Application/Ignixa.OpenEhr.Application.csproj src/Application/Ignixa.OpenEhr.Application/
COPY src/Application/Ignixa.OpenEhr.Domain/Ignixa.OpenEhr.Domain.csproj src/Application/Ignixa.OpenEhr.Domain/
COPY src/DataLayer/Ignixa.OpenEhr.DataLayer.InMemory/Ignixa.OpenEhr.DataLayer.InMemory.csproj src/DataLayer/Ignixa.OpenEhr.DataLayer.InMemory/
COPY src/DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/Ignixa.OpenEhr.DataLayer.SqlServer.csproj src/DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/
COPY src/Core/Ignixa.OpenEhr.Aql/Ignixa.OpenEhr.Aql.csproj src/Core/Ignixa.OpenEhr.Aql/
COPY src/Core/Ignixa.OpenEhr.Fhir.DataTypes/Ignixa.OpenEhr.Fhir.DataTypes.csproj src/Core/Ignixa.OpenEhr.Fhir.DataTypes/
COPY src/Core/Ignixa.OpenEhr.FhirConnect/Ignixa.OpenEhr.FhirConnect.csproj src/Core/Ignixa.OpenEhr.FhirConnect/
COPY src/Core/Ignixa.OpenEhr.Paths/Ignixa.OpenEhr.Paths.csproj src/Core/Ignixa.OpenEhr.Paths/
COPY src/Core/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj src/Core/Ignixa.OpenEhr.Rm/
COPY src/Core/Ignixa.OpenEhr.Sdt/Ignixa.OpenEhr.Sdt.csproj src/Core/Ignixa.OpenEhr.Sdt/
COPY src/Core/Ignixa.OpenEhr.Serialization/Ignixa.OpenEhr.Serialization.csproj src/Core/Ignixa.OpenEhr.Serialization/
COPY src/Core/Ignixa.OpenEhr.Templates/Ignixa.OpenEhr.Templates.csproj src/Core/Ignixa.OpenEhr.Templates/
RUN dotnet restore src/Application/Ignixa.OpenEhr.Web/Ignixa.OpenEhr.Web.csproj --source "${NUGET_SOURCE}"

# Layer 2: sources, and the vendored files they link (the FHIR Connect schemas the FhirConnect project embeds; the
# wildcard that links them builds silently without them). The repository's own policy applies unchanged (warnings
# are errors, analyzers at latest-All).
COPY vendor/fhirconnect-spec/schemas/ vendor/fhirconnect-spec/schemas/
COPY src/ src/
RUN dotnet publish src/Application/Ignixa.OpenEhr.Web/Ignixa.OpenEhr.Web.csproj \
        -c Release --no-restore -p:UseAppHost=false -o /app/publish

# ---- runtime ----------------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_TAG} AS runtime
WORKDIR /app
COPY --from=build /app/publish ./

# No secrets and no environment-specific settings are baked in: the connection string, tenancy and authentication
# come from environment variables at run time (deploy/compose.yaml shows the dev set).
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

# The aspnet image's unprivileged user (uid 1654).
USER app

# The image has bash but no curl or wget. Bash's /dev/tcp needs no extra package: send a minimal HTTP/1.0 request to
# the anonymous liveness endpoint and require a 200 status line.
HEALTHCHECK --interval=15s --timeout=5s --start-period=40s --retries=5 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/live HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && read -r status <&3 && [[ $status == *' 200 '* ]]"]

ENTRYPOINT ["dotnet", "Ignixa.OpenEhr.Web.dll"]
