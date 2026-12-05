import assert from "node:assert/strict";

const base = (process.env.RELAY_URL || "http://127.0.0.1:8787").replace(/\/$/, "");
const wsBase = base.replace(/^http/, "ws");

class Inbox {
  constructor(ws) {
    this.queue = [];
    this.waiters = [];
    this.closed = null;
    ws.addEventListener("message", (event) => {
      const item = typeof event.data === "string"
        ? { text: JSON.parse(event.data) }
        : { bytes: new Uint8Array(event.data) };
      this.queue.push(item);
      this.flush();
    });
    ws.addEventListener("close", (event) => {
      this.closed = { code: event.code, reason: event.reason };
      this.flush();
    });
  }

  flush() {
    for (let i = 0; i < this.waiters.length; i++) {
      const waiter = this.waiters[i];
      const index = this.queue.findIndex(waiter.predicate);
      if (index < 0) continue;
      const item = this.queue.splice(index, 1)[0];
      this.waiters.splice(i, 1);
      clearTimeout(waiter.timer);
      waiter.resolve(item);
      i--;
    }
  }

  next(predicate = () => true, timeout = 3000) {
    const index = this.queue.findIndex(predicate);
    if (index >= 0) {
      return Promise.resolve(this.queue.splice(index, 1)[0]);
    }
    if (this.closed) {
      return Promise.reject(new Error(`socket closed: ${this.closed.code} ${this.closed.reason}`));
    }
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        const index = this.waiters.findIndex((w) => w.timer === timer);
        if (index >= 0) this.waiters.splice(index, 1);
        reject(new Error("timed out waiting for message"));
      }, timeout);
      this.waiters.push({ predicate, resolve, reject, timer });
    });
  }
}

async function openSocket(url) {
  const ws = new WebSocket(url);
  ws.binaryType = "arraybuffer";
  await new Promise((resolve, reject) => {
    ws.addEventListener("open", resolve, { once: true });
    ws.addEventListener("error", () => reject(new Error(`websocket error: ${url}`)), { once: true });
  });
  return ws;
}

function bytesOf(item) {
  assert.ok(item.bytes, `expected binary frame, got ${JSON.stringify(item.text)}`);
  return [...item.bytes];
}

const code = `T${Math.random().toString(36).slice(2, 8).toUpperCase()}`;
let host;
let client;

async function waitForHealth(timeoutMs = 30000) {
  const deadline = Date.now() + timeoutMs;
  let lastError;
  while (Date.now() < deadline) {
    try {
      const response = await fetch(`${base}/health`);
      if (response.ok) return response.json();
    } catch (error) {
      lastError = error;
    }
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  throw new Error(`relay did not start: ${lastError?.message || "timeout"}`);
}

async function recreateRoom(code, timeoutMs = 5000) {
  const deadline = Date.now() + timeoutMs;
  let lastResult = "no response";
  while (Date.now() < deadline) {
    const response = await fetch(`${base}/rooms`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ code })
    });
    if (response.status === 200) return response.json();
    lastResult = `${response.status} ${await response.text()}`;
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
  throw new Error(`room was not released after host disconnect: ${lastResult}`);
}

try {
  const health = await waitForHealth();
  assert.equal(health.ok, true);
  console.log(`health: ${health.service} ${health.version}`);

  const created = await fetch(`${base}/rooms`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ code })
  });
  assert.equal(created.status, 200, `create room failed: ${created.status}`);
  const { token } = await created.json();
  assert.ok(token, "missing host token");
  console.log(`room ${code} created`);

  host = await openSocket(`${wsBase}/room/${code}?role=host&token=${token}`);
  const hostInbox = new Inbox(host);
  const hostWelcome = await hostInbox.next((item) => item.text?.type === "welcome");
  assert.equal(hostWelcome.text.peerId, 0);
  assert.equal(hostWelcome.text.host, true);
  console.log("host welcome ok");

  client = await openSocket(`${wsBase}/room/${code}?role=client&name=Test`);
  const clientInbox = new Inbox(client);
  const clientWelcome = await clientInbox.next((item) => item.text?.type === "welcome");
  assert.equal(clientWelcome.text.peerId, 1);
  assert.equal(clientWelcome.text.host, false);

  const joined = await hostInbox.next((item) => item.text?.type === "peer_joined");
  assert.equal(joined.text.peerId, 1);
  console.log("client welcome + peer_joined ok");

  client.send(new Uint8Array([0xaa, 0xbb]));
  const toHost = await hostInbox.next((item) => item.bytes);
  assert.deepEqual(bytesOf(toHost), [0x01, 0x00, 0xaa, 0xbb]);
  console.log("client -> host relay ok");

  host.send(new Uint8Array([0x01, 0x00, 0xcc, 0xdd]));
  const toClient = await clientInbox.next((item) => item.bytes);
  assert.deepEqual(bytesOf(toClient), [0xcc, 0xdd]);
  console.log("host -> client relay ok");

  host.send(new Uint8Array([0xff, 0xff, 0xee]));
  const broadcast = await clientInbox.next((item) => item.bytes);
  assert.deepEqual(bytesOf(broadcast), [0xee]);
  console.log("host broadcast ok");

  client.close();
  const left = await hostInbox.next((item) => item.text?.type === "peer_left");
  assert.equal(left.text.peerId, 1);
  console.log("peer_left ok");

  host.close();
  host = null;
  client = null;

  const recreated = await recreateRoom(code);
  assert.ok(recreated.token, "missing replacement host token");
  assert.notEqual(recreated.token, token, "host token was not rotated");
  console.log("same room code recreated after host disconnect");

  const orphanCode = `O${Math.random().toString(36).slice(2, 8).toUpperCase()}`;
  const orphanCreated = await fetch(`${base}/rooms`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ code: orphanCode })
  });
  assert.equal(orphanCreated.status, 200, `orphan room create failed: ${orphanCreated.status}`);
  const orphanRecreated = await recreateRoom(orphanCode, 25000);
  assert.ok(orphanRecreated.token, "missing replacement token for orphaned room");
  console.log("orphaned room released when host never connected");

  console.log("PASS");
} catch (error) {
  console.error("FAIL:", error.message);
  process.exitCode = 1;
} finally {
  try { client?.close(); } catch {}
  try { host?.close(); } catch {}
}

// Node keeps the undici WebSocket pool alive; the test is done at this point.
process.exit(process.exitCode ?? 0);
