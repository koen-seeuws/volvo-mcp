# The http server (Volvo.MCP.Http): a hosted server where every user signs in with their own Volvo ID.
# Build:  docker build -t volvo-mcp .
# Run:    see "Hosting the server for several users" in README.md, or deploy/README.md for the published image.

# The SDK runs on the build machine's own architecture and cross-publishes for the target one (amd64 or arm64),
# so multi-architecture images build without emulation.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

RUN case "$TARGETARCH" in arm64) echo linux-arm64 ;; *) echo linux-x64 ;; esac > /tmp/rid

COPY Volvo.MCP.Http/Volvo.MCP.Http.csproj Volvo.MCP.Http/
COPY Volvo.MCP.Core/Volvo.MCP.Core.csproj Volvo.MCP.Core/
COPY Volvo.Api/Volvo.Api.csproj Volvo.Api/
RUN dotnet restore Volvo.MCP.Http/Volvo.MCP.Http.csproj -r "$(cat /tmp/rid)"

COPY . .
RUN dotnet publish Volvo.MCP.Http/Volvo.MCP.Http.csproj -c Release -r "$(cat /tmp/rid)" --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
WORKDIR /app
COPY --from=build /app/Volvo.MCP.Http /app/appsettings.json ./

# The container keeps nothing itself: everything is in the PostgreSQL database of Volvo:ConnectionString.
# Settings come from appsettings.json: mount your own over /app/appsettings.json,
# or override single settings with environment variables such as Volvo__ApiKey.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["./Volvo.MCP.Http"]
