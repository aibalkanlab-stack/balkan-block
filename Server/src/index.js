// Balkan Block relay: one Durable Object per room, WebSocket only.
// The host runs the match. This server only authenticates the host,
// assigns peer ids and forwards binary frames between host and clients.

const MAX_PLAYERS = 8;
const MAX_FRAME_BYTES = 8192;
const ROOM_TTL_MS = 12 * 60 * 60 * 1000;
const HOST_CONNECT_TIMEOUT_MS = 20_000;
const HOST_PEER_ID = 0;
const BROADCAST = 0xffff;
const MAX_MESSAGES_PER_SECOND = 240;

const CORS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type",
  "Access-Control-Max-Age": "86400"
};

function json(data, status = 200) {
  return new Response(JSON.stringify(data), {
    status,
    headers: { "Content-Type": "application/json; charset=utf-8", ...CORS }
  });
}

function normalizeCode(value) {
  return String(value || "").toUpperCase().replace(/[^A-Z0-9]/g, "").slice(0, 12);
}

function randomCode() {
  const alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
  const bytes = crypto.getRandomValues(new Uint8Array(6));
  let code = "";
  for (const byte of bytes) code += alphabet[byte % alphabet.length];
  return code;
}

function toBytes(data) {
  if (data instanceof ArrayBuffer) return new Uint8Array(data);
  if (ArrayBuffer.isView(data)) return new Uint8Array(data.buffer, data.byteOffset, data.byteLength);
  return null;
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    if (request.method === "OPTIONS") {
      return new Response(null, { status: 204, headers: CORS });
    }

    if (url.pathname === "/health") {
      return json({ ok: true, service: "balkan-block-relay", version: env.RELAY_VERSION || "dev" });
    }

    if (url.pathname === "/rooms" && request.method === "POST") {
      let body = {};
      try {
        body = await request.json();
      } catch {
        return json({ error: "invalid_json" }, 400);
      }

      const code = normalizeCode(body.code) || randomCode();
      if (code.length < 3) {
        return json({ error: "invalid_code" }, 400);
      }

      const stub = env.ROOMS.get(env.ROOMS.idFromName(code));
      const created = await stub.fetch("https://room/create", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ code })
      });

      const payload = await created.json();
      return json({ ...payload, code }, created.status);
    }

    const roomMatch = url.pathname.match(/^\/room\/([A-Za-z0-9]{3,12})$/);
    if (roomMatch) {
      if ((request.headers.get("Upgrade") || "").toLowerCase() !== "websocket") {
        return json({ error: "expected_websocket" }, 426);
      }

      const code = normalizeCode(roomMatch[1]);
      const stub = env.ROOMS.get(env.ROOMS.idFromName(code));
      return stub.fetch(request);
    }

    return json({ error: "not_found" }, 404);
  }
};

export class Room {
  constructor(ctx, env) {
    this.ctx = ctx;
    this.env = env;
    this.code = "";
    this.hostToken = null;
    this.createdAt = 0;
    this.host = null;
    this.clients = new Map();
    this.meta = new Map();
  }

  async load() {
    this.hostToken = (await this.ctx.storage.get("hostToken")) || null;
    this.createdAt = (await this.ctx.storage.get("createdAt")) || 0;
    this.code = (await this.ctx.storage.get("code")) || "";
  }

  async fetch(request) {
    const url = new URL(request.url);
    await this.load();

    if (url.pathname === "/create" && request.method === "POST") {
      const now = Date.now();
      const expired = this.createdAt > 0 && now - this.createdAt > ROOM_TTL_MS;
      if (this.hostToken && !expired) {
        return json({ error: "room_exists" }, 409);
      }

      let body = {};
      try {
        body = await request.json();
      } catch {
        return json({ error: "invalid_json" }, 400);
      }

      const code = normalizeCode(body.code);
      if (code.length < 3) {
        return json({ error: "invalid_code" }, 400);
      }

      const token = crypto.randomUUID().replace(/-/g, "");
      this.code = code;
      this.hostToken = token;
      this.createdAt = now;
      await this.ctx.storage.put({ code, hostToken: token, createdAt: now });
      this.ctx.storage.setAlarm(now + HOST_CONNECT_TIMEOUT_MS);
      console.log(`room_created ${code}`);
      return json({ token, expiresAt: now + ROOM_TTL_MS });
    }

    if (!url.pathname.startsWith("/room/")) {
      return json({ error: "not_found" }, 404);
    }

    const code = normalizeCode(url.pathname.slice("/room/".length));
    if (!code) {
      return json({ error: "invalid_code" }, 400);
    }

    if (!this.hostToken || !this.createdAt || Date.now() - this.createdAt > ROOM_TTL_MS) {
      return json({ error: "room_not_found" }, 404);
    }

    const role = url.searchParams.get("role");
    const token = url.searchParams.get("token") || "";
    const name = String(url.searchParams.get("name") || "").slice(0, 32);

    if (role === "host") {
      if (token !== this.hostToken) {
        return json({ error: "invalid_token" }, 403);
      }
    } else if (role === "client") {
      if (!this.host || this.host.readyState !== 1) {
        return json({ error: "no_host" }, 409);
      }
      if (this.clients.size + 1 >= MAX_PLAYERS) {
        return json({ error: "room_full" }, 409);
      }
    } else {
      return json({ error: "invalid_role" }, 400);
    }

    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    server.accept();

    if (role === "host") {
      if (this.host && this.host !== server) {
        try {
          this.host.close(4004, "host_replaced");
        } catch {}
      }
      this.host = server;
      this.ctx.storage.deleteAlarm();
      this.meta.set(server, { role: "host", peerId: HOST_PEER_ID, rateWindow: 0, rateCount: 0 });
      this.sendText(server, {
        type: "welcome",
        peerId: HOST_PEER_ID,
        host: true,
        room: this.code,
        players: this.clients.size + 1
      });
      console.log(`host_joined ${this.code}`);
    } else {
      const peerId = this.allocatePeerId();
      if (peerId < 0) {
        server.close(4003, "room_full");
        return new Response(null, { status: 101, webSocket: client });
      }

      this.clients.set(peerId, server);
      this.meta.set(server, { role: "client", peerId, name, rateWindow: 0, rateCount: 0 });
      this.sendText(server, {
        type: "welcome",
        peerId,
        host: false,
        room: this.code,
        players: this.clients.size + 1
      });
      this.sendText(this.host, { type: "peer_joined", peerId, name, players: this.clients.size + 1 });
      console.log(`client_joined ${this.code} peer=${peerId}`);
    }

    server.addEventListener("message", (event) => this.onMessage(server, event));
    server.addEventListener("close", (event) => {
      this.acknowledgeClose(server, event);
      this.ctx.waitUntil(this.onClose(server));
    });
    server.addEventListener("error", () => this.ctx.waitUntil(this.onClose(server)));

    return new Response(null, { status: 101, webSocket: client });
  }

  allocatePeerId() {
    for (let id = 1; id < MAX_PLAYERS; id++) {
      if (!this.clients.has(id)) return id;
    }
    return -1;
  }

  onMessage(ws, event) {
    const meta = this.meta.get(ws);
    if (!meta) return;

    const now = Date.now();
    if (now - meta.rateWindow > 1000) {
      meta.rateWindow = now;
      meta.rateCount = 0;
    }
    if (++meta.rateCount > MAX_MESSAGES_PER_SECOND) {
      try {
        ws.close(4008, "rate_limit");
      } catch {}
      return;
    }

    const text = typeof event.data === "string" ? event.data : null;
    if (text !== null) {
      this.onText(ws, meta, text);
      return;
    }

    const bytes = toBytes(event.data);
    if (!bytes) return;
    if (bytes.length > MAX_FRAME_BYTES) {
      try {
        ws.close(4009, "frame_too_large");
      } catch {}
      return;
    }

    if (meta.role === "host") {
      if (bytes.length < 2) return;
      const target = bytes[0] | (bytes[1] << 8);
      const payload = bytes.subarray(2);

      if (target === BROADCAST) {
        for (const client of this.clients.values()) this.sendBytes(client, payload);
      } else {
        const client = this.clients.get(target);
        if (client) this.sendBytes(client, payload);
      }
      return;
    }

    if (!this.host || this.host.readyState !== 1) return;
    const framed = new Uint8Array(bytes.length + 2);
    framed[0] = meta.peerId & 0xff;
    framed[1] = (meta.peerId >> 8) & 0xff;
    framed.set(bytes, 2);
    this.sendBytes(this.host, framed);
  }

  onText(ws, meta, text) {
    let message;
    try {
      message = JSON.parse(text);
    } catch {
      return;
    }

    if (message.type === "ping") {
      this.sendText(ws, { type: "pong", t: message.t, peerId: meta.peerId });
      return;
    }

    if (message.type === "status") {
      this.sendText(ws, {
        type: "status",
        room: this.code,
        players: this.clients.size + (this.host ? 1 : 0),
        maxPlayers: MAX_PLAYERS,
        host: !!this.host
      });
    }
  }

  async alarm() {
    await this.load();
    if (!this.hostToken || !this.createdAt) return;
    if (this.host && this.host.readyState === 1) return;

    const expiresAt = this.createdAt + HOST_CONNECT_TIMEOUT_MS;
    if (Date.now() < expiresAt) {
      this.ctx.storage.setAlarm(expiresAt);
      return;
    }

    this.hostToken = null;
    this.createdAt = 0;
    await this.ctx.storage.put({ hostToken: null, createdAt: 0 });
    console.log(`host_connect_timeout ${this.code}`);
  }

  acknowledgeClose(ws, event) {
    try {
      if (event.code >= 1000 && event.code < 5000 && ![1004, 1005, 1006, 1015].includes(event.code)) {
        ws.close(event.code, event.reason);
      } else {
        ws.close();
      }
    } catch {}
  }

  async onClose(ws) {
    const meta = this.meta.get(ws);
    if (!meta) return;

    if (meta.role === "host") {
      if (this.host !== ws) {
        this.meta.delete(ws);
        return;
      }
      this.host = null;
      this.hostToken = null;
      this.createdAt = 0;
      this.meta.delete(ws);
      for (const client of this.clients.values()) {
        this.sendText(client, { type: "host_left" });
        try {
          client.close(4000, "host_left");
        } catch {}
      }
      this.clients.clear();
      for (const [socket, info] of this.meta) {
        if (info.role === "client") this.meta.delete(socket);
      }
      await this.ctx.storage.put({ hostToken: null, createdAt: 0 });
      console.log(`host_left ${this.code}`);
      return;
    }

    const peerId = meta.peerId;
    if (this.clients.get(peerId) === ws) {
      this.clients.delete(peerId);
      this.meta.delete(ws);
      this.sendText(this.host, { type: "peer_left", peerId, players: this.clients.size + 1 });
      console.log(`client_left ${this.code} peer=${peerId}`);
    }
  }

  sendText(ws, data) {
    if (!ws || ws.readyState !== 1) return;
    try {
      ws.send(JSON.stringify(data));
    } catch {}
  }

  sendBytes(ws, bytes) {
    if (!ws || ws.readyState !== 1) return;
    try {
      if (typeof ws.bufferedAmount === "number" && ws.bufferedAmount > 1_000_000) {
        ws.close(4009, "slow_client");
        return;
      }
      ws.send(bytes);
    } catch {}
  }
}
