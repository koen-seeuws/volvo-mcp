# Deploying the http server with Docker and Portainer

GitHub Actions builds the image of the http server (`Volvo.MCP.Http`) and publishes it to the GitHub Container
Registry. The home server runs two environments from it, each its own Portainer stack with its own database, and
pulls the images from there, so GitHub never needs access to your network.

```
pull request  ──► CI (build + tests) and a test build of the image (not published)
merge to main ──► ghcr.io/koen-seeuws/volvo-mcp:test    (and :sha-<commit>)  ──► test
manual run    ──► ghcr.io/koen-seeuws/volvo-mcp:test    (and :sha-<commit>)  ──► test
tag v1.2.3    ──► ghcr.io/koen-seeuws/volvo-mcp:latest  (and :1.2.3, :1.2)   ──► production
```

The image runs on amd64 and arm64 (e.g. a Raspberry Pi).

## Trying a pull request on test

To try a pull request on the test environment before merging it, run the *Docker image* workflow by hand on the
pull request's branch: *Actions* → *Docker image* → *Run workflow* → pick the branch. Or from the command line:

```bash
gh workflow run docker.yml --ref feature/my-branch
```

That publishes the branch as `:test`. The next merge to `main` overwrites it again.

## Releasing to production

Every merge to `main` updates the `:test` image. When test looks good, tag that commit and push the tag:

```bash
git checkout main && git pull
git tag v1.0.0
git push origin v1.0.0
```

Or create a release on GitHub with a new `v1.0.0` tag. The *Docker image* workflow then publishes `:latest`.

These tags only version the http server's image. The stdio server's NuGet package has its own version and is
published by hand (see *Publishing the stdio server* in the [main README](../README.md#publishing-the-stdio-server)).

## One-time setup

1. **Make the image public**, so the server can pull it without credentials: after the first image is
   published, open the package on GitHub (repository → *Packages* → *volvo-mcp* → *Package settings*) and
   change its visibility to *Public*. Or keep it private and add `ghcr.io` as a registry in Portainer with a
   personal access token that has the `read:packages` scope.
2. **Set up your Volvo application** as described in the
   [main README](../README.md#set-up-your-volvo-application), with a redirect URI for each environment:
   - `https://volvo.example.com/oauth/volvo/callback`
   - `https://volvo-test.example.com/oauth/volvo/callback`
3. **Create two stacks** in Portainer from the same compose file: *Stacks* → *Add stack* → *Repository*, this
   repository, reference `refs/heads/main`, compose path `deploy/docker-compose.yml`. Name them `volvo-mcp`
   (production) and `volvo-mcp-test` (test); the name keeps their containers and networks apart.
4. **Set each stack's environment variables** (see the top of `docker-compose.yml`):

   | Variable              | production                        | test                              |
   |-----------------------|-----------------------------------|-----------------------------------|
   | `STACK_NAME`          | `volvo-mcp` (or leave out)        | `volvo-mcp-test`                  |
   | `IMAGE_TAG`           | `latest` (or leave it out)        | `test`                            |
   | `DATA_DIR`            | `/opt/stacks/volvo-mcp`           | `/opt/stacks/volvo-mcp-test`      |
   | `TUNNEL_ALIAS`        | `volvo-mcp` (or leave out)        | `volvo-mcp-test`                  |
   | `PUBLIC_BASE_URL`     | `https://volvo.example.com`       | `https://volvo-test.example.com`  |
   | `POSTGRES_PASSWORD`   | its own (letters and digits only) | its own (letters and digits only) |
   | `VOLVO_API_KEY`       | your VCC API key                  | your VCC API key                  |
   | `VOLVO_CLIENT_ID`     | your client id                    | your client id                    |
   | `VOLVO_CLIENT_SECRET` | your client secret                | your client secret                |

   Both stacks must have a different `STACK_NAME`, `DATA_DIR` and `TUNNEL_ALIAS`: they'd otherwise replace each
   other's containers, share a database folder, or the tunnel couldn't tell them apart. Keep `STACK_NAME` the same
   as the Portainer stack's name.
5. **Deploy each stack**, after setting up the tunnel below. On first start the server creates its database tables.
6. **Allow yourself to sign in.** Nobody can at first. Add `https://volvo.example.com/mcp` to your MCP client and
   sign in: the page that refuses you shows your Volvo ID user id. Set it as the stack's `ALLOWED_USER_1`
   (`ALLOWED_USER_2` to `ALLOWED_USER_5` are for others) and update the stack. `ALLOW_ALL_USERS=true` lets every
   Volvo ID user sign in instead: they only reach their own cars, but use your API key's quota.

## HTTPS through the Cloudflare Tunnel

The servers have no port open on the host: they join the Docker network of your cloudflared tunnel, `cloudflared`
(set `TUNNEL_NETWORK` only if yours is named differently; check Portainer → *Networks*), each under its
`TUNNEL_ALIAS`. The databases stay on their stack's own network, out of reach of the tunnel and other stacks.

1. Deploy the cloudflared stack first: these stacks only join its network and won't deploy without it.
2. In the Cloudflare dashboard, add a public hostname to the tunnel for each environment:
   - `volvo.example.com` → `http://volvo-mcp:8080`
   - `volvo-test.example.com` → `http://volvo-mcp-test:8080`
3. Set each stack's `PUBLIC_BASE_URL` to its address.

cloudflared terminates HTTPS; the server always answers as its `PUBLIC_BASE_URL`. Don't put these hostnames behind
Cloudflare Access: MCP clients can't get past its sign-in page. The server has its own sign-in.

`https://volvo.example.com/healthz` answers `ok` when the server is up.

## Updating

Once a new image is published, open the stack in Portainer and choose *Pull and redeploy* with *Re-pull image*
switched on: the test stack after a merge, the production stack after a tag. The server brings the database schema
up to date on startup. To pin production to a version instead of `latest`, set its `IMAGE_TAG` (e.g. `1.2.0`) and
update the stack; to roll back, set it to the previous version.

## Data and backups

Each environment keeps its data in PostgreSQL, in a folder on the server: `<DATA_DIR>/postgres`, e.g.
`/opt/stacks/volvo-mcp/postgres` and `/opt/stacks/volvo-mcp-test/postgres` (`DATA_DIR` has to be an absolute path,
because Portainer resolves relative paths inside its own copy of the repository). Docker creates the folder on first
start and PostgreSQL makes it its own (user 999), so you may need `sudo` to look inside. Redeploying, updating or
even removing the stack leaves it alone.

Back up with a dump, which is safe while the server runs (production; use `volvo-mcp-test-db-1` for test):

```bash
docker exec volvo-mcp-db-1 pg_dump -U volvo_mcp volvo_mcp > volvo-mcp.sql
```

Copying the folder itself is only safe while the stack is stopped. Keep backups private: they hold the Volvo tokens
of everyone who signed in, and the keys that decrypt them. Without a backup, everyone has to sign in again.
