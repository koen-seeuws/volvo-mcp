# Volvo MCP Server

An [MCP](https://modelcontextprotocol.io/) server that exposes the [Volvo Cars APIs](https://developer.volvocars.com/apis/) as tools:

| API | What it covers |
| --- | --- |
| [Connected Vehicle API v2](https://developer.volvocars.com/apis/connected-vehicle/v2/overview/) | Vehicle details and status (doors, windows, tyres, warnings, diagnostics, odometer, statistics) and remote commands (lock, unlock, climatisation, honk/flash) |
| [Energy API v2](https://developer.volvocars.com/apis/energy/v2/overview/) | Battery charge level, electric range and charging state |
| [Energy Device API v1](https://developer.volvocars.com/apis/energy-device-api/v1/overview/) | Volvo wallbox control, charging sessions and RFID ID tokens |
| [Location API v1](https://developer.volvocars.com/apis/location/v1/overview/) | Last known location of the vehicle |

The server runs in one of two ways:

- **stdio** (the default): your MCP client starts the server on your machine. It acts for one Volvo ID user,
  configured in `appsettings.json`.
- **http**: you host the server, and everyone who connects signs in with their own Volvo ID and only reaches
  their own cars. See [Hosting the server for several users](#hosting-the-server-for-several-users).

## Configuration

The server reads its settings from `appsettings.json`, next to the executable (`bin/<configuration>/net10.0/<rid>/`
when you build from source, the publish folder or `/app` in the container). Every setting is in the `Volvo` section:
the settings both transports use sit directly in it, and the ones for a single transport in `Volvo:Stdio` or
`Volvo:Http`. Each transport ignores the other one's section.

```json
{
  "Volvo": {
    "ApiKey": "<your VCC API key>",
    "ClientId": "<your client id>",
    "ClientSecret": "<your client secret>",
    "Stdio": {
      "RefreshToken": "<your refresh token>",
      "Vin": ""
    }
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
| `Volvo:Stdio:AccessToken` | * | A Volvo ID access token. A [test access token](https://developer.volvocars.com/apis/docs/test-access-tokens/) works for trying things out, but expires after about an hour. |
| `Volvo:ClientId` | * | OAuth2 client id of your published application. |
| `Volvo:ClientSecret` | * | OAuth2 client secret of your published application. |
| `Volvo:Stdio:RefreshToken` | * | A refresh token from the [authorisation code flow](https://developer.volvocars.com/apis/docs/authorisation/). |
| `Volvo:Stdio:Vin` | no | VIN used when a tool is called without one. Only needed with several cars: with one, the server finds it. |
| `Volvo:Stdio:WallboxId` | no | Wallbox EVSE ID (shown on the document Volvo provides with the wallbox) used when a wallbox tool is called without one. |
| `Volvo:Stdio:TokenCachePath` | no | Where the rotated refresh token is stored. Defaults to `~/.volvo-mcp/tokens.json`; set it to an empty string to keep it in memory only. |
| `Volvo:BaseUrl` | no | Base URL of the APIs. Defaults to `https://api.volvocars.com/`. |
| `Volvo:VolvoIdIssuer` | no | Volvo ID's issuer; its endpoints and signing keys come from its discovery document. Defaults to `https://auth.volvocars.com/realms/volvocars`. Replaces `Volvo:TokenEndpoint` and `Volvo:Http:VolvoIdIssuer`. |

\* Set either `Volvo:Stdio:AccessToken`, or `Volvo:ClientId` + `Volvo:ClientSecret` + `Volvo:Stdio:RefreshToken`
(optionally together with an access token). With the refresh settings the server refreshes the access token
whenever it expires. Volvo ID rotates refresh tokens on every refresh, so the latest one is kept in the token
cache file; when you configure a new `Volvo:Stdio:RefreshToken` it takes precedence over the cached one.

Earlier versions read `AccessToken`, `RefreshToken`, `TokenCachePath`, `Vin` and `WallboxId` straight from the `Volvo`
section. They are no longer read there: move them into `Volvo:Stdio` (as environment variables, `Volvo__Stdio__RefreshToken`
and so on). The server logs a warning for each one it still finds in the old place.

The access token must carry the scopes of the endpoints you use (for example `conve:doors_status`,
`energy:state:read` or `location:read`); each tool's description lists the scopes it needs.

### Volvo ID migration (deadline 31 January 2027)

Volvo ID is [moving to a new sign-in service](https://developer.volvocars.com/news/volvoid-migration/). OAuth clients
whose id starts with `dc-` stop working after 31 January 2027. This server already uses the new service
(`auth.volvocars.com`) and PKCE, so only your settings change:

1. On [your account](https://developer.volvocars.com/account/), create a new application. Its client id starts with
   `vid-dc-`, and it comes with a new VCC API key.
2. Set `Volvo:ClientId`, `Volvo:ClientSecret` and `Volvo:ApiKey` to the new values. If you set
   `Volvo:VolvoIdIssuer` (or the older `Volvo:TokenEndpoint` or `Volvo:Http:AuthorizationEndpoint`) to a
   `volvoid.eu.volvocars.com` address, remove them.
3. Sign in again, as tokens from the old client do not work with the new one:
   - **stdio:** get a new refresh token with the new client (authorization code flow with PKCE) and set
     `Volvo:Stdio:RefreshToken`. It replaces the one in the token cache.
   - **http:** nothing to do. When a user's old refresh token is refused, the server asks their MCP client to sign
     in again.
4. Once everything works, delete the old `dc-` application.

## Hosting the server for several users

With `Volvo:Transport` set to `http` the server listens for MCP's Streamable HTTP transport at `/mcp`. Nobody configures a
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
4. The server stores the user's Volvo refresh token (encrypted), sends the browser back to `/authorize`, and gives
   the client its **own** tokens. MCP clients never see Volvo tokens.

When Volvo ID stops accepting a user's refresh token, the server revokes that user's tokens, so their client starts
a new sign-in on its own.

### Set up your Volvo application

On the [Volvo Cars developer portal](https://developer.volvocars.com/account/):

- Add `https://<your host>/oauth/volvo/callback` as a redirect URI.
- Enable the scopes the tools use, plus `openid`, which tells the server who signed in. The server asks for all of
  them by default; set `Volvo:Http:Scopes` to ask for fewer.
- To allow users by email address, also enable `email` and add it to `Volvo:Http:Scopes`. Without it, list users by
  their Volvo ID user id: someone who is not allowed yet sees theirs when they try to sign in.
- Other people can only sign in once Volvo has published your application. Until then, only your own Volvo ID works.

### Settings

In `appsettings.json` (or overridden as described under [Configuration](#configuration)):

```json
{
  "Volvo": {
    "Transport": "http",
    "ApiKey": "<your VCC API key>",
    "ClientId": "<your client id>",
    "ClientSecret": "<your client secret>",
    "Http": {
      "PublicUrl": "https://volvo.example.com",
      "AllowedUsers": [ "<your Volvo ID user id>" ]
    }
  }
}
```

| Setting | Required | Description |
| --- | --- | --- |
| `Volvo:Transport` | yes | `http`. Also `--transport http`. The container sets it for you. |
| `Volvo:Http:PublicUrl` | yes | The URL people reach the server at, such as `https://volvo.example.com`. Serve it at the root of a domain, over HTTPS. |
| `Volvo:ApiKey` | yes | Your application's VCC API key. |
| `Volvo:ClientId`, `Volvo:ClientSecret` | yes | Your application's OAuth2 credentials. |
| `Volvo:Http:AllowedUsers` | * | Volvo ID user ids (or email addresses, when `Volvo:Http:Scopes` includes `email`) that may sign in. As environment variables: `Volvo__Http__AllowedUsers__0`, `Volvo__Http__AllowedUsers__1`, … |
| `Volvo:Http:AllowAllUsers` | * | `true` lets every Volvo ID user sign in. They only reach their own cars, but use your API key's quota. |
| `Volvo:Http:DataPath` | no | Folder for the database and the encryption keys. Defaults to `~/.volvo-mcp` (`/data` in the container). |
| `Volvo:Http:RequestsPerMinute` | no | Most MCP requests per user per minute. Defaults to 60. |
| `Volvo:Http:Scopes` | no | Space-separated scopes to ask for at sign-in. Must include `openid`. Add `email` to list email addresses in `Volvo:Http:AllowedUsers`. |
| `Volvo:VolvoIdIssuer` | no | Volvo ID's issuer. Defaults to `https://auth.volvocars.com/realms/volvocars`. |
| `ASPNETCORE_URLS` or `ASPNETCORE_HTTP_PORTS` | no | Where the server listens (environment variables). The container listens on port 8080. |

\* With neither set, nobody can sign in. To allow yourself, sign in once: the page that refuses you shows your user
id. Add it to `Volvo:Http:AllowedUsers` and restart.

The `Volvo:Stdio` section is ignored over http. A tool called
without a VIN uses the user's only car; with several, the user has to name one. Wallbox tools always need the EVSE ID.

### Run it with Docker

```bash
docker build -t volvo-mcp .
```

```bash
docker run -d --name volvo-mcp -p 127.0.0.1:8080:8080 -v volvo-mcp:/data -v "$PWD/appsettings.json:/app/appsettings.json:ro" volvo-mcp
```

This mounts your own `appsettings.json` over the one in the image. You can also leave it out and pass each setting
as an environment variable instead, e.g. `-e Volvo__ApiKey=... -e Volvo__Http__PublicUrl=https://volvo.example.com`.

Put a reverse proxy that terminates HTTPS in front of it (Caddy, nginx, Traefik or a cloud load balancer). The server
answers as `Volvo:Http:PublicUrl` whatever address the proxy forwards to, so no forwarded headers are needed. `/healthz`
answers `ok` for health checks. Then add `https://volvo.example.com/mcp` to your MCP client as a remote server (in
Claude, as a custom connector); the client handles the sign-in.

### Things to know

- **Keep `/data` safe.** It holds the database and the keys that decrypt the stored Volvo refresh tokens; the keys are
  not encrypted at rest. Back it up: without the keys, everyone has to sign in again.
- **Run one instance.** Tokens are kept in a SQLite file and refreshes are coordinated in memory.
- **Upgrading from a version before OpenIddict?** The database is now `volvo-mcp.db`; the old `server.db` is no longer
  read and can be deleted. Clients connected before have to be removed and added again in each MCP client.
- **Every connection needs the user's approval.** Each client registers itself, so the consent page is the only
  thing standing between a link someone sends you and their client getting access to your car: read it before you
  continue.

## About this project

This project was created using the C# MCP server project template.

The MCP server is built as a self-contained application and does not require the .NET runtime to be installed on the target machine.
However, since it is self-contained, it must be built for each target platform separately.
By default, the template is configured to build for:
* `win-x64`
* `win-arm64`
* `osx-arm64`
* `linux-x64`
* `linux-arm64`
* `linux-musl-x64`

If your users require more platforms to be supported, update the list of runtime identifiers in the project's `<RuntimeIdentifiers />` element.

See [aka.ms/nuget/mcp/guide](https://aka.ms/nuget/mcp/guide) for the full guide.

## Checklist before publishing to NuGet.org

- Test the MCP server locally using the steps below.
- Update the package metadata in the .csproj file, in particular the `<PackageId>`.
- Update `.mcp/server.json` to declare your MCP server's inputs.
  - See [configuring inputs](https://aka.ms/nuget/mcp/guide/configuring-inputs) for more details.
- Pack the project using `dotnet pack`.

The `bin/Release` directory will contain the package file (.nupkg), which can be [published to NuGet.org](https://learn.microsoft.com/nuget/nuget-org/publish-a-package).

## Developing locally

To test this MCP server from source code (locally) without using a built MCP server package, you can configure your IDE to run the project directly using `dotnet run`. Put your settings in `appsettings.Development.json` (git-ignored) next to `appsettings.json`; `DOTNET_ENVIRONMENT=Development` makes the server read it.

`Properties/launchSettings.json` has an `http` and a `stdio` profile, both in Development, for Rider, Visual Studio
and `dotnet run --launch-profile http` (which listens on `http://localhost:5050`). MCP clients should not start the
server through a launch profile: `dotnet run` then writes "Using launch settings from…" to stdout, which breaks the
stdio protocol. Pass `--no-launch-profile` and set `DOTNET_ENVIRONMENT` yourself, as in the example below.

**Claude Code** picks up the `.mcp.json` in the repository root, which connects to the http server at
`http://localhost:5050/mcp`. Claude Code does not start that server: run the `http` launch profile first (or
`dotnet run --launch-profile http`). Then open Claude Code in this folder, approve the `volvo` server, and run `/mcp` to
sign in: your browser opens the consent page and then Volvo ID. The server needs these settings, in user secrets or
`appsettings.Development.json`:

```json
{
  "Volvo": {
    "ApiKey": "<your VCC API key>",
    "ClientId": "<your client id>",
    "ClientSecret": "<your client secret>",
    "Http": {
      "PublicUrl": "http://localhost:5050",
      "AllowedUsers": [ "<your Volvo ID user id>" ]
    }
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
        "<PATH TO PROJECT DIRECTORY>",
        "--no-launch-profile",
        "--",
        "--transport",
        "stdio"
      ],
      "env": {
        "DOTNET_ENVIRONMENT": "Development"
      }
    }
  }
}
```

Refer to the VS Code or Visual Studio documentation for more information on configuring and using MCP servers:

- [Use MCP servers in VS Code](https://code.visualstudio.com/docs/copilot/chat/mcp-servers)
- [Use MCP servers in Visual Studio](https://learn.microsoft.com/visualstudio/ide/mcp-servers)

## Testing the MCP Server

Once configured, ask your MCP client something like `Is my car locked?` or `How much charge does my EX30 have?`. It should call the matching tool on the `Volvo.MCP` server and show you the results.

The Volvo API clients live in their own library, `Volvo.Api`: a service per API (Connected Vehicle, Energy, Energy
Device and Location) with its models. It knows nothing about MCP or sign-in; the server registers it with
`AddVolvoApi()` and gives it an `IVolvoTokenSource` for the access tokens.

The unit tests in `tests/` need no Volvo account; run them with:

```bash
dotnet test Volvo.MCP.slnx
```

## Publishing to NuGet.org

1. Run `dotnet pack -c Release` to create the NuGet package
2. Publish to NuGet.org with `dotnet nuget push bin/Release/*.nupkg --api-key <your-api-key> --source https://api.nuget.org/v3/index.json`

## Using the MCP Server from NuGet.org

Once the MCP server package is published to NuGet.org, you can configure it in your preferred IDE. Both VS Code and Visual Studio use the `dnx` command to download and install the MCP server package from NuGet.org.

- **VS Code**: Create a `<WORKSPACE DIRECTORY>/.vscode/mcp.json` file
- **Visual Studio**: Create a `<SOLUTION DIRECTORY>\.mcp.json` file

For both VS Code and Visual Studio, the configuration file uses the following server definition:

```json
{
  "servers": {
    "Volvo.MCP": {
      "type": "stdio",
      "command": "dnx",
      "args": [
        "<your package ID here>",
        "--version",
        "<your package version here>",
        "--yes"
      ]
    }
  }
}
```

## More information

.NET MCP servers use the [ModelContextProtocol](https://www.nuget.org/packages/ModelContextProtocol) C# SDK. For more information about MCP:

- [Official Documentation](https://modelcontextprotocol.io/)
- [Protocol Specification](https://spec.modelcontextprotocol.io/)
- [GitHub Organization](https://github.com/modelcontextprotocol)
- [MCP C# SDK](https://csharp.sdk.modelcontextprotocol.io/)
