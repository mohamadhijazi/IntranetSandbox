# AI Intranet containers

Use Docker Engine with Compose v2 or Docker Desktop in Linux container mode on x86-64. Extract the release ZIP and open a terminal in the folder containing `images.tar`. Load the web and initialization images once.

```sh
docker load -i images.tar
```

Choose one command or run all three. SQLite is embedded. Docker downloads MySQL 8.4 or PostgreSQL 16 on first use if the selected database image is missing.

| Database | Start | First administrator |
| --- | --- | --- |
| SQLite | `docker compose -f docker-compose.sqlite.yml up -d --wait` | [Open setup](https://localhost:7445/setup) |
| MySQL | `docker compose -f docker-compose.mysql.yml up -d --wait` | [Open setup](https://localhost:7443/setup) |
| PostgreSQL | `docker compose -f docker-compose.postgres.yml up -d --wait` | [Open setup](https://localhost:7444/setup) |

Each stack binds only to localhost and generates its own self-signed certificate. Expect a browser certificate warning. Use this release for local testing on a trusted machine. Complete setup promptly on each instance to claim the first administrator account. The `init` container exits successfully after it creates the keys. Web and database services continue running.

**Use trusted files only.** The local stacks omit ClamAV and explicitly disable upload scanning. Deployments outside these stacks default to requiring a working scanner for uploads.

Set `SQLITE_HTTPS_PORT`, `MYSQL_HTTPS_PORT` or `POSTGRES_HTTPS_PORT` before starting to change a port. These stacks reuse the corresponding source trial's project and data by default. To keep an existing installation separate, use a different port and add `-p my-new-project` after `docker compose` on every command for that instance.

To inspect logs or stop a stack, use its matching Compose file.

```sh
docker compose -f docker-compose.sqlite.yml logs --tail 100
docker compose -f docker-compose.sqlite.yml down
```

Keep the extracted files. Start again with the same command and project name to reuse the data. Back up all project volumes together, including the keys. Adding `-v` to `down` deletes the volumes and can permanently destroy access to your data.
