# AI Intranet

The [v1.0.0.0 release](https://github.com/mohamadhijazi/IntranetSandbox/releases/tag/v1.0.0.0) includes prebuilt Linux x86-64 containers for local use with SQLite, MySQL 8.4 and PostgreSQL 16.

Download `AI-Intranet-v1.0.0.0-linux-amd64.zip`, extract it and run these commands from the folder containing `images.tar`.

```sh
docker load -i images.tar
docker compose -f docker-compose.sqlite.yml up -d --wait
```

Open [SQLite setup](https://localhost:7445/setup) and create the first administrator. The local HTTPS certificate is self-signed. See the [container guide](AiIntranet/docker/RELEASE.md) for MySQL, PostgreSQL, ports and persistence, or the [application README](AiIntranet/README.md) for features and source builds.

## Build and verify a release

With PowerShell 7.4+, Git, and Docker Compose v2, run these commands from the repository root. The build packages the committed `HEAD` using the version in `AiIntranet/Directory.Build.props`. Use a fresh output directory for each build of the same version.

```powershell
./AiIntranet/docker/New-Release.ps1
./AiIntranet/docker/Test-Release.ps1 ./AiIntranet/temp/releases/AI-Intranet-v1.0.0.0-linux-amd64.zip
```

The test verifies the checksum, loads the images and exercises setup, persistence and login in temporary Compose projects for all three databases.
