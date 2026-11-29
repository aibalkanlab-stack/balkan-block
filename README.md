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

Pushing a `v*` tag (or running the workflow manually with a version) triggers
`.github/workflows/release.yml`. It builds the Windows player, packages the
installer, and publishes `BalkanBlock-Windows.zip` plus `version.json` as a
GitHub release. Installed copies read `update-url.txt` from their build folder
and download the new version automatically.

Required repository secrets: `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`.

## Local build

Unity 6000.6.10f1. Use **Balkan Block → Build Windows**, then:

```powershell
.\Logs\publish-release.ps1 -Version 0.3.0
```
