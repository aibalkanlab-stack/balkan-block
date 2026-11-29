# Balkan Block relay

Cloudflare Worker + Durable Object used for online rooms. The host runs the
match; the relay only forwards binary frames between the host and up to seven
clients.

## Local development

```powershell
cd "C:\NASI PROJEKTI\IGRE\Server"
npm install
npx wrangler dev --port 8787
```

In a second terminal:

```powershell
npm test
```

## Deploy

```powershell
npx wrangler login
npx wrangler deploy
```

Deployed URL: `https://balkan-block-relay.aibalkanlab.workers.dev`

The Windows client reads it from `CloudTransport.DefaultRelayUrl` in
`Assets/Scripts/Networking/CloudTransport.cs`. For a local test, point that
constant at your `wrangler dev` address.

Debug launch from the built folder:

```powershell
.\BalkanBlock.exe --cloud-host --code BALKAN --name Host --online-autostart
.\BalkanBlock.exe --cloud-join --code BALKAN --name Igrac
```

## Protocol

- `POST /rooms` with `{ "code": "BALKAN" }` creates a room and returns
  `{ "code": "...", "token": "...", "expiresAt": 0 }`. The token is only
  returned to the host and must never be shown to clients.
- `GET /room/:code?role=host&token=...` opens the host WebSocket.
- `GET /room/:code?role=client&name=...` opens a client WebSocket.
- Server sends JSON text frames: `welcome`, `peer_joined`, `peer_left`,
  `host_left`, `pong`, `status`.
- Client binary frames are forwarded to the host prefixed with a 2-byte
  little-endian sender peer id.
- Host binary frames start with a 2-byte little-endian target peer id;
  `0xFFFF` broadcasts to all clients. The rest of the frame is forwarded.
- Peer id `0` is always the host. Clients get ids `1..7`.
