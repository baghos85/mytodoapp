# syntax=docker/dockerfile:1
# Migration image mytodoapp-migrate (SPEC 10.5, ADR-018). Build context: repository root
# (it needs infra/sql/grant-api-user.sql as well as src/backend):
#   docker build -f src/backend/Migrate.Dockerfile .

# go-sqlcmd, pinned and checksum-verified. Extracted in a throwaway Alpine stage because busybox tar reads .tar.bz2
# out of the box: no package install (apt-get update timed out on GitHub runners, LEARNINGS 2026-11-29), and the
# image is already used for the web build. The binary is smoke-tested in the final image below.
FROM node:24-alpine AS sqlcmd
ARG SQLCMD_VERSION=1.11.0
ARG SQLCMD_SHA256=2e41111d2e00782d50b9f8887bf603890af1e85e308708703e4ce27dc3c410e7
ADD --checksum=sha256:${SQLCMD_SHA256} \
    https://github.com/microsoft/go-sqlcmd/releases/download/v${SQLCMD_VERSION}/sqlcmd-linux-amd64.tar.bz2 \
    /tmp/sqlcmd.tar.bz2
RUN mkdir /out && tar -xjf /tmp/sqlcmd.tar.bz2 -C /out sqlcmd

# EF Core migration bundle: a self-contained executable that applies the migrations in
# MyTodoApp.Infrastructure/Persistence/Migrations (it needs no .NET runtime in the final image).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS efbundle
WORKDIR /src
# dotnet-ef comes from the local tool manifest, so its version is pinned in the repo.
COPY .config/dotnet-tools.json .config/
RUN dotnet tool restore
COPY src/backend/ src/backend/
# `dotnet ef` builds the projects but doesn't restore them.
RUN dotnet restore src/backend/MyTodoApp.Api/MyTodoApp.Api.csproj
RUN dotnet ef migrations bundle     --project src/backend/MyTodoApp.Infrastructure     --startup-project src/backend/MyTodoApp.Api     --configuration Release     --self-contained -r linux-x64     -o /out/efbundle

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0 AS final
WORKDIR /app
COPY --from=sqlcmd /out/sqlcmd /usr/local/bin/sqlcmd
RUN sqlcmd --version
COPY --from=efbundle /out/efbundle /app/efbundle
COPY infra/sql/grant-api-user.sql /app/sql/grant-api-user.sql
COPY --chmod=755 src/backend/migrate-entrypoint.sh /app/entrypoint.sh
# Non-root user built into the .NET images.
USER $APP_UID
ENTRYPOINT ["/app/entrypoint.sh"]
