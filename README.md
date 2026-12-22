# Volvo MCP Server

<!-- mcp-name: io.github.koen-seeuws/volvo-mcp -->

> This is an unofficial project. It is not affiliated with, endorsed by or supported by Volvo Cars.

An [MCP](https://modelcontextprotocol.io/) server that exposes the [Volvo Cars APIs](https://developer.volvocars.com/apis/) as tools:

| API | What it covers |
| --- | --- |
| [Connected Vehicle API v2](https://developer.volvocars.com/apis/connected-vehicle/v2/overview/) | Vehicle details and status (doors, windows, tyres, warnings, diagnostics, odometer, statistics) and remote commands (lock, unlock, climatisation, honk/flash) |
| [Energy API v2](https://developer.volvocars.com/apis/energy/v2/overview/) | Battery charge level, electric range and charging state |
| [Energy Device API v1](https://developer.volvocars.com/apis/energy-device-api/v1/overview/) | Volvo wallbox control, charging sessions and RFID ID tokens |
| [Location API v1](https://developer.volvocars.com/apis/location/v1/overview/) | Last known location of the vehicle |

There are two servers with the same tools:

- **stdio** (`Volvo.MCP.Stdio`, the `Volvo.MCP` NuGet package): your MCP client starts the server on your machine.
  It acts for one Volvo ID user: you. See [Quick start](#quick-start).
- **http** (`Volvo.MCP.Http`, the container image): you host the server, and everyone who connects signs in with
  their own Volvo ID and only reaches their own cars. See [Hosting the server for several users](#hosting-the-server-for-several-users).

## Quick start

This runs the stdio server from NuGet. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), whose `dnx`
command downloads and starts the server, and an application of your own on the
[Volvo Cars developer portal](https://developer.volvocars.com/account/).

1. In your Volvo application, add `http://localhost:5051/callback` as a redirect URI, and enable `openid` and the scopes
   the tools use. Note its VCC API key, client id and client secret.
2. Sign in once from a terminal. It opens your browser on Volvo ID and keeps the refresh token in
   `~/.volvo-mcp/tokens.json`.

   On macOS and Linux:

   ```bash
   export Volvo__ClientId='<your client id>'
   export Volvo__ClientSecret='<your client secret>'
   dnx Volvo.MCP --version 0.1.0-beta --yes -- login
   ```

   In PowerShell:

   ```powershell
   $env:Volvo__ClientId = '<your client id>'
   $env:Volvo__ClientSecret = '<your client secret>'
   dnx Volvo.MCP --version 0.1.0-beta --yes -- login
   ```

3. Add the server to your MCP client:

   ```json
   {
     "mcpServers": {
       "volvo": {
         "type": "stdio",
         "command": "dnx",
         "args": ["Volvo.MCP", "--version", "0.1.0-beta", "--yes", "--verbosity", "quiet"],
         "env": {
           "Volvo__ApiKey": "<your VCC API key>",
           "Volvo__ClientId": "<your client id>",
           "Volvo__ClientSecret": "<your client secret>"
         }
       }
     }
   }
   ```

   VS Code (`.vscode/mcp.json`) and Visual Studio (`.mcp.json` next to the solution) name the outer object `servers`
   instead of `mcpServers`. `--verbosity quiet` keeps `dnx`'s own messages out of the stdio protocol.

The tools can unlock the car, start its engine and change how it charges, so let your MCP client ask before it runs them.

## Configuration

When you run the stdio server from NuGet, set environment variables, as in the quick start: `Volvo:ApiKey` in the table
below becomes `Volvo__ApiKey`. Otherwise, each server reads its settings from `appsettings.json`, next to the executable (`bin/<configuration>/net10.0/<rid>/`
of its project when you build from source, the publish folder or `/app` in the container). Every setting is in the
`Volvo` section.

```json
{
  "Volvo": {
    "ApiKey": "<your VCC API key>",
    "ClientId": "<your client id>",
    "ClientSecret": "<your client secret>",
    "Vin": ""
  }
}
```

Any setting can be overridden without editing the file, which is handy for secrets: with an environment variable
(`:` becomes `__`, e.g. `Volvo__ApiKey`) or a command-line argument (e.g. `--Volvo:ApiKey=...`). When
`DOTNET_ENVIRONMENT` is `Development`, `appsettings.Development.json` is read on top of `appsettings.json`; it is
git-ignored, so it is a good place for your own keys while developing.

Every Volvo API needs your application's **VCC API key** and a **Volvo ID access token** for the user
whose vehicle you query:

| Setting | Required | Description |
| --- | --- | --- |
| `Volvo:ApiKey` | yes | Your application's VCC API key, from [your account](https://developer.volvocars.com/account/). |
| `Volvo:AccessToken` | * | A Volvo ID access token. A [test access token](https://developer.volvocars.com/apis/docs/test-access-tokens/) works for trying things out, but expires after about an hour. |
| `Volvo:ClientId` | * | OAuth2 client id of your published application. |
| `Volvo:ClientSecret` | * | OAuth2 client secret of your published application. |
| `Volvo:RefreshToken` | no | A refresh token from the [authorisation code flow](https://developer.volvocars.com/apis/docs/authorisation/). Not needed when you sign in with `login`. |
| `Volvo:Vin` | no | VIN used when a tool is called without one. Only needed with several cars: with one, the server finds it. |
| `Volvo:WallboxId` | no | Wallbox EVSE ID (shown on the document Volvo provides with the wallbox) used when a wallbox tool is called without one. |
| `Volvo:TokenCachePath` | no | Where the refresh token from `login`, and each one Volvo ID rotates it to, is stored. Defaults to `~/.volvo-mcp/tokens.json`; set it to an empty string to keep it in memory only (`login` then does not work). |
| `Volvo:LoginRedirectUri` | no | Where Volvo ID sends your browser back to after `login`. Defaults to `http://localhost:5051/callback`; it must be a `http://localhost` address with a port. |
| `Volvo:Scopes` | no | Space-separated scopes `login` asks for. Defaults to `openid` and every scope the tools use. |
| `Volvo:BaseUrl` | no | Base URL of the APIs. Defaults to `https://api.volvocars.com/`. |
| `Volvo:VolvoIdIssuer` | no | Volvo ID's issuer; its endpoints and signing keys come from its discovery document. Defaults to `https://auth.volvocars.com/realms/volvocars`. |

\* Set `Volvo:ClientId` + `Volvo:ClientSecret` and sign in once with `login` (see below), or set
`Volvo:AccessToken`. With the client credentials the server refreshes the access token whenever it expires.
Volvo ID rotates refresh tokens on every refresh, so the latest one is kept in the token cache file. Instead of
`login` you can also set a refresh token you got yourself in `Volvo:RefreshToken`; a newly configured one
takes precedence over the cached one.

### Signing in (stdio)

The stdio server cannot sign you in itself: your MCP client starts it and talks to it over stdin/stdout, with no
browser in between. Sign in once from a terminal instead:

```bash
dnx Volvo.MCP --version 0.1.0-beta --yes -- login
```

From source, run `dotnet run --project Volvo.MCP.Stdio -- login`; with a published executable, `Volvo.MCP.Stdio login`. The command reads the same settings as the server,
so set `Volvo:ClientId` and `Volvo:ClientSecret` in `appsettings.json`, user secrets or environment variables that the
terminal sees too (not only in your MCP client's configuration). It opens your browser on Volvo ID, waits on
`Volvo:LoginRedirectUri` for Volvo ID to send the browser back, and stores the refresh token in the token cache
file. From then on the server refreshes the tokens itself. When Volvo ID stops accepting the refresh token, a tool call
says so: run `login` again.

Register `http://localhost:5051/callback` (or your `Volvo:LoginRedirectUri`) as a redirect URI of your Volvo
application.


The access token must carry the scopes of the endpoints you use (for example `conve:doors_status`,
`energy:state:read` or `location:read`); each tool's description lists the scopes it needs.

### Volvo ID migration (deadline 31 January 2027)

Volvo ID is [moving to a new sign-in service](https://developer.volvocars.com/news/volvoid-migration/). OAuth clients
whose id starts with `dc-` stop working after 31 January 2027. This server already uses the new service
(`auth.volvocars.com`) and PKCE, so only your settings change:

1. On [your account](https://developer.volvocars.com/account/), create a new application. Its client id starts with
   `vid-dc-`, and it comes with a new VCC API key.
2. Set `Volvo:ClientId`, `Volvo:ClientSecret` and `Volvo:ApiKey` to the new values. If you set
   `Volvo:VolvoIdIssuer` to a `volvoid.eu.volvocars.com` address, remove it.
3. Sign in again, as tokens from the old client do not work with the new one:
   - **stdio:** run `login` again (and register its redirect URI on the new application). If you set
     `Volvo:RefreshToken` yourself, replace it with one from the new client instead.
   - **http:** nothing to do. When a user's old refresh token is refused, the server asks their MCP client to sign
     in again.
4. Once everything works, delete the old `dc-` application.

## Hosting the server for several users

The http server (`Volvo.MCP.Http`) listens for MCP's Streamable HTTP transport at `/mcp`. Nobody configures a
token: when an MCP client first connects, the user is asked to sign in with their own Volvo ID, and every tool call
afterwards uses that user's token.

### How the sign-in works

The server is the OAuth authorization server for MCP clients, built on [OpenIddict](https://documentation.openiddict.com/),
and brokers the sign-in to Volvo ID:

1. The MCP client calls `/mcp` without a token and gets `401`, pointing it to the server's OAuth metadata.
2. The client registers itself and opens `/authorize` in the browser. The user sees a consent page naming the
   client, and approves it.
3. The server sends the user to Volvo ID with **your** application's client id, and Volvo ID sends them back to
   `/oauth/volvo/callback`. OpenIddict's client handles this sign-in: state, nonce, PKCE, the code exchange and the
   check of Volvo ID's identity token.
4. The server stores the user's Volvo tokens (encrypted), sends the browser back to `/authorize`, and gives
   the client its **own** tokens. MCP clients never see Volvo tokens.

When Volvo ID stops accepting a user's refresh token, the server revokes that user's tokens, so their client starts
a new sign-in on its own.

### Set up your Volvo application

On the [Volvo Cars developer portal](https://developer.volvocars.com/account/):

- Add `https://<your host>/oauth/volvo/callback` as a redirect URI.
- Enable the scopes the tools use, plus `openid`, which tells the server who signed in. The server asks for all of
  them by default; set `Volvo:Scopes` to ask for fewer.
- To allow users by email address, also enable `email` and add it to `Volvo:Scopes`. Without it, list users by
  their Volvo ID user id: someone who is not allowed yet sees theirs when they try to sign in.
- Other people can only sign in once Volvo has published your application. Until then, only your own Volvo ID works.

### Settings

In `appsettings.json` (or overridden as described under [Configuration](#configuration)):

```json
{
  "Volvo": {
    "ApiKey": "<your VCC API key>",
    "ClientId": "<your client id>",
    "ClientSecret": "<your client secret>",
    "PublicUrl": "https://volvo.example.com",
    "ConnectionString": "Host=db.example.com;Database=volvo_mcp;Username=volvo_mcp;Password=<password>",
    "AllowedUsers": [ "<your Volvo ID user id>" ]
  }
}
```

| Setting | Required | Description |
| --- | --- | --- |
| `Volvo:PublicUrl` | yes | The URL people reach the server at, such as `https://volvo.example.com`. Serve it at the root of a domain, over HTTPS. |
| `Volvo:ConnectionString` | yes | The PostgreSQL database, as an [Npgsql connection string](https://www.npgsql.org/doc/connection-string-parameters.html) (not a `postgres://` URL). Add `SSL Mode=VerifyFull` when it is reached over a network you do not control. Not used in Development, which [uses SQLite](#the-http-servers-database). |
| `Volvo:ApiKey` | yes | Your application's VCC API key. |
| `Volvo:ClientId`, `Volvo:ClientSecret` | yes | Your application's OAuth2 credentials. |
| `Volvo:AllowedUsers` | * | Volvo ID user ids (or email addresses, when `Volvo:Scopes` includes `email`) that may sign in. As environment variables: `Volvo__AllowedUsers__0`, `Volvo__AllowedUsers__1`, … |
| `Volvo:AllowAllUsers` | * | `true` lets every Volvo ID user sign in. They only reach their own cars, but use your API key's quota. |
| `Volvo:RequestsPerMinute` | no | Most MCP requests per user per minute. Defaults to 60. |
| `Volvo:Scopes` | no | Space-separated scopes to ask for at sign-in. Must include `openid`. Add `email` to list email addresses in `Volvo:AllowedUsers`. |
| `Volvo:VolvoIdIssuer` | no | Volvo ID's issuer. Defaults to `https://auth.volvocars.com/realms/volvocars`. |
| `ASPNETCORE_URLS` or `ASPNETCORE_HTTP_PORTS` | no | Where the server listens (environment variables). The container listens on port 8080. |

\* With neither set, nobody can sign in. To allow yourself, sign in once: the page that refuses you shows your user
id. Add it to `Volvo:AllowedUsers` and restart.

The stdio server's `Vin` and `WallboxId` do not apply over http: a tool called without a VIN uses the user's only car; with several, the user has to name one. Wallbox tools always need the EVSE ID.

### Run it with Docker

The server needs an empty PostgreSQL database and a user that may create tables in it. It creates and upgrades its
tables when it starts. Two messages in the log are harmless: a failed query for `__EFMigrationsHistory` the first time,
and `Cannot load library libgssapi_krb5.so.2`, which is only needed to sign in to PostgreSQL with Kerberos.

GitHub Actions publishes the image to the GitHub Container Registry as `ghcr.io/koen-seeuws/volvo-mcp`. To run it with
its own PostgreSQL database behind a Cloudflare Tunnel, use the Docker Compose file in
[`deploy`](https://github.com/koen-seeuws/volvo-mcp/blob/main/deploy/README.md). Or build and run it yourself:

```bash
docker build -t volvo-mcp .
```

```bash
docker run -d --name volvo-mcp -p 127.0.0.1:8080:8080 -v "$PWD/appsettings.json:/app/appsettings.json:ro" volvo-mcp
```

This mounts your own `appsettings.json` over the one in the image. You can also leave it out and pass each setting
as an environment variable instead, e.g. `-e Volvo__ApiKey=... -e Volvo__PublicUrl=https://volvo.example.com`.
In the connection string, `localhost` is the container itself: use the name or address of the database server.

Put a reverse proxy that terminates HTTPS in front of it (Caddy, nginx, Traefik or a cloud load balancer). The server
answers as `Volvo:PublicUrl` whatever address the proxy forwards to, so no forwarded headers are needed. `/healthz`
answers `ok` for health checks. Then add `https://volvo.example.com/mcp` to your MCP client as a remote server (in
Claude, as a custom connector); the client handles the sign-in.

### Things to know

- **Keep the database private.** It holds the Volvo tokens of everyone who signed in and also the keys that decrypt
  them, which are not encrypted themselves. Back it up: without it, everyone has to sign in again.
- **You can run several instances** with the same database and settings. They share sign-ins and Volvo access tokens,
  and take turns refreshing them: Volvo ID accepts a refresh token only once. Rate limits count per instance.
- **Upgrading from a version that kept its data in `/data`?** The server starts with an empty PostgreSQL database;
  nothing is copied. Clients connected before have to be removed and added again in each MCP client.
- **Every connection needs the user's approval.** Each client registers itself, so the consent page is the only
  thing standing between a link someone sends you and their client getting access to your car: read it before you
  continue.

## Developing locally

To test this MCP server from source code (locally) without using a built MCP server package, you can configure your IDE to run the project directly using `dotnet run`. Put your settings in an `appsettings.Development.json` (git-ignored) next to the project's `appsettings.json`, or in user secrets, which both servers share; `DOTNET_ENVIRONMENT=Development` makes the server read them.

Each server has a launch profile in Development for Rider, Visual Studio and `dotnet run`: `stdio` in `Volvo.MCP.Stdio`
and `http` in `Volvo.MCP.Http` (`dotnet run --project Volvo.MCP.Http`, which listens on `http://localhost:5050`). MCP clients should not start the
server through a launch profile: `dotnet run` then writes "Using launch settings from…" to stdout, which breaks the
stdio protocol. Pass `--no-launch-profile` and set `DOTNET_ENVIRONMENT` yourself, as in the example below.

**Claude Code** picks up the `.mcp.json` of the project folder you open it in. In `Volvo.MCP.Stdio` it starts the stdio
server itself. In `Volvo.MCP.Http` it connects to the http server at `http://localhost:5050/mcp`, which Claude Code does
not start: run the `http` launch profile first (or `dotnet run --project Volvo.MCP.Http`). Then open Claude Code in that folder, approve the `volvo` server, and run `/mcp` to
sign in: your browser opens the consent page and then Volvo ID. The server needs these settings, in user secrets or
`appsettings.Development.json`:

```json
{
  "Volvo": {
    "ApiKey": "<your VCC API key>",
    "ClientId": "<your client id>",
    "ClientSecret": "<your client secret>",
    "PublicUrl": "http://localhost:5050",
    "AllowedUsers": [ "<your Volvo ID user id>" ]
  }
}
```

Register `http://localhost:5050/oauth/volvo/callback` as a redirect URI of your Volvo application.

To run the stdio server from source instead, for example in VS Code (`.vscode/mcp.json`) or Visual Studio, use:

```json
{
  "servers": {
    "Volvo.MCP": {
      "type": "stdio",
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "<PATH TO THE REPOSITORY>/Volvo.MCP.Stdio",
        "--no-launch-profile"
      ],
      "env": {
        "DOTNET_ENVIRONMENT": "Development"
      }
    }
  }
}
```

Sign in first with `dotnet run --project Volvo.MCP.Stdio -- login`, which uses the `stdio` launch profile and
therefore the Development settings.

Refer to the VS Code or Visual Studio documentation for more information on configuring and using MCP servers:

- [Use MCP servers in VS Code](https://code.visualstudio.com/docs/copilot/chat/mcp-servers)
- [Use MCP servers in Visual Studio](https://learn.microsoft.com/visualstudio/ide/mcp-servers)

### The http server's database

In Development the http server needs no PostgreSQL: it keeps its data in a SQLite file, `volvo-mcp.db` in `~/.volvo-mcp`
(or the folder in `Volvo:DataPath`). In every other environment, `Staging` included, it uses PostgreSQL.

Each database has its own migrations. After changing the model in `ServerDatabase.cs`, add one for both; a test fails when
one is missing. In `Volvo.MCP.Http`, with [`dotnet-ef`](https://learn.microsoft.com/ef/core/cli/dotnet) installed:

```bash
dotnet ef migrations add <Name> --context SqliteServerDbContext --output-dir OAuth/Migrations/Sqlite
```

```bash
dotnet ef migrations add <Name> --context PostgresServerDbContext --output-dir OAuth/Migrations/Postgres
```

## Testing the MCP Server

Once configured, ask your MCP client something like `Is my car locked?` or `How much charge does my EX30 have?`. It should call the matching tool on the `Volvo.MCP` server and show you the results.

The repository has these projects:

| Project | What it holds |
| --- | --- |
| `Volvo.MCP.Stdio` | The stdio server, packed as the `Volvo.MCP` dotnet tool. |
| `Volvo.MCP.Http` | The http server: the sign-in with OpenIddict and its database (PostgreSQL, or SQLite in Development). Built into the container image. |
| `Volvo.MCP.Core` | What both servers share: the tools, picking the default vehicle, and refreshing Volvo ID tokens. |
| `Volvo.Api` | A service per Volvo API (Connected Vehicle, Energy, Energy Device and Location) with its models. It knows nothing about MCP or sign-in; the servers register it with `AddVolvoApi()` and give it an `IVolvoTokenSource` for the access tokens. |
| `Volvo.MCP.Stdio.Tests` | Unit tests for the parts of the stdio server. |
| `Volvo.MCP.Http.Tests` | Unit tests for the parts of the http server, and in `Integration` tests that run the whole server in memory and sign in like a browser would, against a stand-in for Volvo ID and the Volvo APIs. |
| `Volvo.MCP.Core.Tests` | Unit tests for what the servers share: `Volvo.MCP.Core` and `Volvo.Api`. |

The tests need no Volvo account. Those for PostgreSQL start it in Docker, and are skipped when Docker is not running.
Run them with:

```bash
dotnet test Volvo.MCP.slnx
```

Or leave out the slower integration tests:

```bash
dotnet test Volvo.MCP.slnx --filter "FullyQualifiedName!~Tests.Integration"
```

## Publishing the stdio server

NuGet.org never lets you replace a version, so check the package before you push it.

1. Raise the version in `Volvo.MCP.Stdio.csproj`, in both places in `Volvo.MCP.Stdio/.mcp/server.json`, and in the
   examples above. A test fails when they differ.
2. Run `dotnet pack Volvo.MCP.Stdio -c Release`. This creates a self-contained package for each platform in
   `<RuntimeIdentifiers>`, and the `Volvo.MCP` package that points to them.
3. Push all of them to NuGet.org:

   ```bash
   dotnet nuget push "Volvo.MCP.Stdio/bin/Release/*.nupkg" --skip-duplicate --api-key <your-api-key> --source https://api.nuget.org/v3/index.json
   ```

4. Once NuGet.org lists the package, publish it to the [MCP Registry](https://registry.modelcontextprotocol.io/) with
   [`mcp-publisher`](https://modelcontextprotocol.io/registry/quickstart). In `Volvo.MCP.Stdio/.mcp`, run
   `mcp-publisher login github` and then `mcp-publisher publish`. The registry checks that the package's README has the
   `mcp-name` comment at the top of this file.

## More information

.NET MCP servers use the [ModelContextProtocol](https://www.nuget.org/packages/ModelContextProtocol) C# SDK. For more information about MCP:

- [Official Documentation](https://modelcontextprotocol.io/)
- [Protocol Specification](https://spec.modelcontextprotocol.io/)
- [GitHub Organization](https://github.com/modelcontextprotocol)
- [MCP C# SDK](https://csharp.sdk.modelcontextprotocol.io/)

## License

[MIT](https://github.com/koen-seeuws/volvo-mcp/blob/main/LICENSE)
