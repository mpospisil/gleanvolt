# syntax=docker/dockerfile:1
#
# Linux container image for the Gleanvolt worker (issues #26, #35). Builds both Linux
# architectures from this one file; Windows Nano Server needs its own, because a Dockerfile targets
# one OS -- see Dockerfile.windows.
#
# Cross-compiled, not emulated: the SDK stage is pinned to the *builder's* architecture with
# $BUILDPLATFORM and targets the requested one via `dotnet publish -a $TARGETARCH`, so an amd64 CI
# runner produces an arm64 image at native speed. The runtime stage contains no RUN instruction, so
# no foreign-architecture binary ever executes at build time and QEMU is not needed at all.
#
#   docker build --platform linux/arm64 -t gleanvolt-controller .   # the Pi
#   docker build --platform linux/amd64 -t gleanvolt-controller .   # an x64 host
#
# CI publishes both under one name as a multi-platform manifest list, so a deploy names a tag and
# never an architecture (deploy/README.md). See docs/DECISIONS.md for why this and not an on-device
# build.

ARG DOTNET_VERSION=10.0

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
ARG TARGETARCH

# What the built worker will report at startup and to Home Assistant. CI passes the release version
# and the commit; a plain `docker build` takes the default and is honestly labelled a local build.
# See src/Gleanvolt.Hosting/BuildInfo.cs.
#
# The default mirrors Directory.Build.props by hand, because .dockerignore keeps that file out of the
# build context on purpose and this stage therefore cannot read the product line from it. A mirror
# can drift, so DockerfileTests asserts this literal against <MajorMinorVersion> -- bumping the minor
# there without changing it here fails the test rather than shipping an image that misreports itself.
ARG VERSION=1.5.0-dev
ARG SOURCE_REVISION=

WORKDIR /source

# Restore against the project files alone, so the slow restore layer stays cached until a dependency
# actually changes -- not on every source edit.
#
# Every project the worker references transitively has to be listed: restore reads the whole graph, and
# a project file that is not here fails the publish below with NETSDK1004 rather than being restored
# late. A new project under src/ therefore needs a line here, one in Dockerfile.windows, and nothing
# else -- which is why DockerfileTests asserts all three stay in step.
COPY Gleanvolt.slnx ./
COPY src/Gleanvolt.Core/Gleanvolt.Core.csproj                     src/Gleanvolt.Core/
COPY src/Gleanvolt.Devices.Abstractions/Gleanvolt.Devices.Abstractions.csproj src/Gleanvolt.Devices.Abstractions/
COPY src/Gleanvolt.Modbus/Gleanvolt.Modbus.csproj                 src/Gleanvolt.Modbus/
COPY src/Gleanvolt.Devices.Solax/Gleanvolt.Devices.Solax.csproj   src/Gleanvolt.Devices.Solax/
COPY src/Gleanvolt.Devices.Huawei/Gleanvolt.Devices.Huawei.csproj src/Gleanvolt.Devices.Huawei/
COPY src/Gleanvolt.Api/Gleanvolt.Api.csproj                       src/Gleanvolt.Api/
COPY src/Gleanvolt.Infrastructure/Gleanvolt.Infrastructure.csproj src/Gleanvolt.Infrastructure/
COPY src/Gleanvolt.Web/Gleanvolt.Web.csproj                       src/Gleanvolt.Web/
COPY src/Gleanvolt.Hosting/Gleanvolt.Hosting.csproj               src/Gleanvolt.Hosting/
COPY src/Gleanvolt.Worker/Gleanvolt.Worker.csproj                 src/Gleanvolt.Worker/
COPY src/Gleanvolt.Discovery/Gleanvolt.Discovery.csproj           src/Gleanvolt.Discovery/
COPY src/Gleanvolt.Discovery.Cli/Gleanvolt.Discovery.Cli.csproj   src/Gleanvolt.Discovery.Cli/
COPY src/Gleanvolt.Providers.Contracts/Gleanvolt.Providers.Contracts.csproj src/Gleanvolt.Providers.Contracts/
COPY src/Gleanvolt.Providers.Client/Gleanvolt.Providers.Client.csproj src/Gleanvolt.Providers.Client/
COPY src/Gleanvolt.Providers.Testing/Gleanvolt.Providers.Testing.csproj src/Gleanvolt.Providers.Testing/
COPY src/Gleanvolt.Chargers.Hosting/Gleanvolt.Chargers.Hosting.csproj src/Gleanvolt.Chargers.Hosting/
COPY src/Gleanvolt.Devices.Hosting/Gleanvolt.Devices.Hosting.csproj src/Gleanvolt.Devices.Hosting/
COPY src/Gleanvolt.Inverters.Hosting/Gleanvolt.Inverters.Hosting.csproj src/Gleanvolt.Inverters.Hosting/
COPY src/Gleanvolt.Plugins.Hosting/Gleanvolt.Plugins.Hosting.csproj src/Gleanvolt.Plugins.Hosting/
COPY src/Gleanvolt.Cars.Hosting/Gleanvolt.Cars.Hosting.csproj src/Gleanvolt.Cars.Hosting/
COPY src/Gleanvolt.Feeds.Hosting/Gleanvolt.Feeds.Hosting.csproj src/Gleanvolt.Feeds.Hosting/
COPY src/Gleanvolt.Providers.Server/Gleanvolt.Providers.Server.csproj src/Gleanvolt.Providers.Server/
RUN dotnet restore src/Gleanvolt.Worker/Gleanvolt.Worker.csproj -a "$TARGETARCH"

COPY src/ src/
RUN dotnet publish src/Gleanvolt.Worker/Gleanvolt.Worker.csproj \
        -a "$TARGETARCH" \
        -c Release \
        --no-restore \
        --self-contained false \
        -p:Version="$VERSION" \
        -p:SourceRevisionId="$SOURCE_REVISION" \
        -o /app \
    # The two directories the app writes to, both relative to WORKDIR: Serilog's file sink
    # ("logs/gleanvolt-.log") and the charging-session SQLite store ("data/sessions.db"). Created now, in
    # the natively-executing stage, so the runtime stage needs no RUN of its own. The deploy stack
    # bind-mounts host directories over both -- see deploy/docker-compose.yml. Without those mounts
    # the app still starts and writes here, into the container, and loses it all on the next
    # `docker rm`; the session history is the part that cannot be regenerated.
    && mkdir -p /app/logs /app/data

# The ASP.NET runtime rather than the plain one: the worker hosts the self-hosted UI (issue #44), so
# its assemblies bind the Microsoft.AspNetCore.App shared framework and the process will not start
# without it -- including when Web:Enabled is false, because the framework reference is a property of
# the build, not of the configuration. It costs roughly 25 MB of image over dotnet/runtime and no
# measurable memory while nothing is listening.
#
# Debian-based rather than a chiseled variant: it carries tzdata and ICU (log timestamps and
# SolarForecast.ForDate are timezone-sensitive) and keeps a shell for diagnosing a headless Pi.
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS runtime

# The non-root user shipped in the .NET base images. Declared explicitly rather than relying on the
# inherited $APP_UID, because the host directory bind-mounted over /app/logs must be chowned to this
# same id (deploy/README.md documents it).
ARG APP_UID=1654

WORKDIR /app
COPY --from=build --chown=${APP_UID}:${APP_UID} /app .

# The terms travel with the artifact. An image is pulled far more often than the repository it came
# from is read, and a registry label can be stripped by anything that re-tags or re-pushes it; a file
# inside the image cannot. Whoever holds the container can always answer "under what licence".
#
# Both files, so the image is self-contained: LICENSE refers to LICENSE-MIT for the earlier versions
# whose permissions this licence change cannot and does not withdraw.
COPY --chown=${APP_UID}:${APP_UID} LICENSE LICENSE-MIT THIRD-PARTY-NOTICES.md /app/

# The same statement in the form a registry, a scanner or `docker inspect` can read. The Dockerfile
# is the source of it for both images; publish-image.yml passes the identical value to
# metadata-action so its own licence auto-detection cannot overwrite this with a stale answer.
LABEL org.opencontainers.image.licenses="PolyForm-Noncommercial-1.0.0"

USER ${APP_UID}

# No diagnostic IPC socket: nothing here attaches a profiler, and it is one less writable path.
ENV DOTNET_EnableDiagnostics=0

# Documentation only -- EXPOSE opens no port by itself, and most of the time none is open: the UI
# binds nothing at all while Web:Enabled is false (see NoListenServer). The number is the default
# from WebOptions.Port; a deployment that changes Web:Port must publish that port instead, not this
# line (see deploy/docker-compose.yml).
EXPOSE 8090

ENTRYPOINT ["dotnet", "Gleanvolt.Worker.dll"]
