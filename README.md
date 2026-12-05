# Balkan Block

Windows tactical shooter prototype. Online matches are host-authoritative and
support up to 8 players. The host runs the match; a Cloudflare Worker only
relays binary packets between players.

## Play

Install `BalkanBlock-Setup.exe` (from the latest GitHub release or `Builds/`).
The installer creates a desktop shortcut and a Start Menu entry.

1. Open **Online**.
2. One player enters a room code and presses **HOSTUJ**.
3. Others enter the same code, their name, and press **POVEŽI SE**.
4. The host presses **ZAPOČNI MEČ** (or uses `--online-autostart`).

Debug launch from the installed folder:

```powershell
.\BalkanBlock.exe --cloud-host --code BALKAN --name Host --online-autostart
.\BalkanBlock.exe --cloud-join --code BALKAN --name Igrac
```

## Online relay

The relay lives in `Server/` as a Cloudflare Worker + Durable Object. Deploy it
with `npx wrangler deploy`; the current URL is configured in
`Assets/Scripts/Networking/CloudTransport.cs`. See `Server/README.md` for the
protocol and local testing.

## Releases and auto-update

Releases are published from a machine with a licensed Unity installation
(Unity 6 cannot activate its license on GitHub-hosted runners):

1. Build in Unity (**Balkan Block → Build Windows**).
2. Publish:

```powershell
.\Logs\publish-release.ps1 -Version 0.3.1 -Repo aibalkanlab-stack/balkan-block
```

The script writes `version.txt` / `update-url.txt` into the build, packages
`BalkanBlock-Windows.zip` and `version.json`, rebuilds the installer, and
uploads both files to a GitHub release via `gh`. Installed copies read
`update-url.txt` from their build folder and download the new version
automatically on the next launch.

## Local build

Unity 6000.6.10f1. Use **Balkan Block → Build Windows**, then:

```powershell
.\Logs\publish-release.ps1 -Version 0.3.0
```
