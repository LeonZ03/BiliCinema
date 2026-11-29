import assert from "node:assert/strict";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join as joinPath } from "node:path";
import { afterEach, beforeEach, test } from "node:test";
import { Miniflare, convertV4MiniflareOptions } from "miniflare";
import { CloudRoom } from "../src/cloud-room.mjs";

let mf;

async function createMiniflare(extra = {}) {
  const cloudRoomPath = "src/cloud-room.mjs";
  let cloudRoomContents;
  if (extra.testClock) {
    cloudRoomContents = await readFile(cloudRoomPath, "utf8");
    cloudRoomContents = cloudRoomContents
      .replace("const now = () => Date.now();", "const now = () => globalThis.__testNow ?? Date.now();")
      .replace("  async fetch(request) {", `  async fetch(request) {
    const testUrl = new URL(request.url);
    if (testUrl.pathname === "/__test/advance") {
      globalThis.__testNow = Number(testUrl.searchParams.get("time"));
      if (testUrl.searchParams.get("alarm") === "1") await this.alarm();
      return new Response("ok");
    }`);
  }
  return new Miniflare(convertV4MiniflareOptions({
    resourcePersistencePath: extra.resourcePersistencePath,
    bindings: extra.bindings,
    modules: [
      { type: "ESModule", path: "src/worker.mjs" },
      { type: "ESModule", path: cloudRoomPath, ...(cloudRoomContents ? { contents: cloudRoomContents } : {}) },
    ],
    durableObjects: {
      REGISTRY: { className: "RoomRouteRegistry", useSQLite: true },
      ROOMS: { className: "CloudRoom", useSQLite: true },
    },
    compatibilityDate: "2026-10-08",
  }));
}

beforeEach(async () => { mf = await createMiniflare(); });

afterEach(async () => mf?.dispose());

async function connect(roomCode, headers = {}) {
  const suffix = roomCode ? `?room=${encodeURIComponent(roomCode)}` : "";
  const response = await mf.dispatchFetch(`http://localhost/v2/ws${suffix}`, {
    headers: { upgrade: "websocket", ...headers },
  });
  if (response.status !== 101) return { response };
  const socket = response.webSocket;
  socket.accept();
  const messages = [];
  socket.addEventListener("message", event => messages.push(JSON.parse(event.data)));
  socket.addEventListener("error", () => {});
  return { socket, messages, response };
}

function send(peer, value) { peer.socket.send(JSON.stringify(value)); }

async function message(peer, predicate = () => true) {
  const found = peer.messages.findIndex(predicate);
  if (found >= 0) return peer.messages.splice(found, 1)[0];
  return new Promise((resolve, reject) => {
    let pollTimer;
    const timeout = setTimeout(() => {
      clearTimeout(pollTimer);
      reject(new Error("Timed out waiting for room message"));
    }, 1500);
    const poll = () => {
      const index = peer.messages.findIndex(predicate);
      if (index < 0) {
        pollTimer = setTimeout(poll, 5);
        return;
      }
      clearTimeout(timeout);
      resolve(peer.messages.splice(index, 1)[0]);
    };
    poll();
  });
}

async function createRoom() {
  const host = await connect();
  assert.equal(host.response.status, 101);
  send(host, { type: "create" });
  const welcome = await message(host, value => value.type === "welcome");
  return { host, welcome };
}

async function join(roomCode, clientId) {
  const guest = await connect(roomCode);
  assert.equal(guest.response.status, 101);
  send(guest, { type: "join", roomCode, ...(clientId ? { clientId } : {}) });
  return { guest, welcome: await message(guest, value => value.type === "welcome") };
}

async function nextError(peer) { return message(peer, value => value.type === "error"); }

test("v2 create and join use the room query and return reconnect identities", async () => {
  const { host, welcome: hostWelcome } = await createRoom();
  assert.equal(hostWelcome.role, "host");
  assert.equal(hostWelcome.snapshot.capacity, 5);
  assert.equal(hostWelcome.roomCode.length, 22);

  const { welcome: guestWelcome } = await join(hostWelcome.roomCode);
  assert.equal(guestWelcome.role, "guest");
  assert.match(guestWelcome.clientId, /^[A-Za-z0-9_-]{22}$/);
  assert.match(guestWelcome.memberId, /^[A-Za-z0-9_-]{22}$/);
  assert.equal(guestWelcome.snapshot.memberCount, 2);
  host.socket.close();
});

test("only the room creator can create, hosts own playback controls, and capacity is five", async () => {
  const { host, welcome } = await createRoom();
  const second = await connect(welcome.roomCode);
  send(second, { type: "create" });
  assert.equal((await nextError(second)).code, "join_or_create_required");

  const guests = [];
  for (let index = 0; index < 4; index++) guests.push(await join(welcome.roomCode));
  const full = await connect(welcome.roomCode);
  send(full, { type: "join", roomCode: welcome.roomCode });
  assert.equal((await nextError(full)).code, "room_full");

  send(guests[0].guest, { type: "select", media: { aid: 1 } });
  assert.equal((await nextError(guests[0].guest)).code, "host_only");
  for (const item of guests) item.guest.socket.close();
  host.socket.close();
});

test("playlist edits are host-only, revisioned, persisted in late join snapshots, and media transitions require current readiness", async () => {
  const { host, welcome } = await createRoom();
  const { guest, welcome: guestWelcome } = await join(welcome.roomCode);
  const items = [
    { media: { episodeId: 11, cid: 101 }, title: "First", cover: "https://i0.hdslb.com/bfs/archive/cover.jpg" },
    { media: { cid: 202, aid: 22 }, title: "Second", durationSeconds: 120 },
    { media: { bvid: "BV1234567890" }, title: "Third" },
  ];
  let version = guestWelcome.snapshot.version;
  const apply = async (peer, command) => {
    send(peer, command);
    const result = await message(host, value => value.type === "snapshot" && value.snapshot.version > version);
    version = result.snapshot.version;
    return result.snapshot;
  };
  send(guest, { type: "playlistSet", revision: 0, items, autoplay: true });
  assert.deepEqual(await nextError(guest), { type: "error", code: "host_only", requestType: "playlistSet" });
  let snapshot = await apply(host, { type: "playlistSet", revision: 0, items, autoplay: true });
  assert.equal(snapshot.playlist.revision, 1);
  assert.equal(snapshot.playlist.items.length, 3);
  send(host, { type: "playlistSet", revision: 0, items, autoplay: true });
  assert.equal((await nextError(host)).code, "playlist_conflict");

  const { welcome: late } = await join(welcome.roomCode);
  assert.deepEqual(late.snapshot.playlist.items, items);
  assert.equal(late.snapshot.playlist.revision, 1);
  version = late.snapshot.version;

  snapshot = await apply(host, { type: "playlistPlay", revision: 1, mediaRevision: 0, index: 1 });
  assert.equal(snapshot.playlist.revision, 2);
  assert.equal(snapshot.media.cid, 202);
  assert.equal(snapshot.mediaRevision, 1);
  assert.equal(snapshot.positionSeconds, 0);
  assert.equal(snapshot.playlist.items.length, 2);
  assert.equal(snapshot.waitingForReady, true);
  send(host, { type: "sync", media: { cid: 202, aid: 22 }, positionSeconds: 90, rate: 1, playing: true });
  assert.equal((await nextError(host)).code, "media_changed", "an old same-media history sync cannot override a queued start at zero");
  assert.equal(snapshot.positionSeconds, 0);
  send(host, { type: "ready", ready: true });
  snapshot = (await message(host, value => value.type === "snapshot" && value.snapshot.version > version)).snapshot;
  version = snapshot.version;
  assert.equal(snapshot.playing, false, "legacy readiness cannot release a playlist media transition");
  send(host, { type: "ready", ready: true, mediaRevision: 0 });
  assert.equal((await nextError(host)).code, "media_changed");
  snapshot = await apply(host, { type: "ready", ready: true, mediaRevision: 1 });
  assert.equal(snapshot.playing, true);
  snapshot = await apply(host, { type: "ready", ready: false });
  assert.equal(snapshot.waitingForReady, true);
  snapshot = await apply(host, { type: "ready", ready: true });
  assert.equal(snapshot.playing, true, "legacy readiness remains compatible after the media transition is released");
  host.socket.close();
  guest.socket.close();
});

test("playlist auto advance occurs once, stop marks finished, and manual selection keeps other queue order", async () => {
  const { host, welcome } = await createRoom();
  const items = [1, 2, 3, 4].map(aid => ({ media: { aid }, title: `Episode ${aid}` }));
  let version = welcome.snapshot.version;
  const apply = async command => {
    send(host, command);
    const result = await message(host, value => (value.type === "snapshot" && value.snapshot.version > version) || value.type === "error");
    assert.equal(result.type, "snapshot", `${command.type} failed: ${result.code}`);
    version = result.snapshot.version;
    return result.snapshot;
  };
  let snapshot = await apply({ type: "playlistSet", revision: 0, items, autoplay: true, start: true });
  assert.equal(snapshot.playlist.revision, 1);
  assert.equal(snapshot.playlist.current.title, "Episode 1");
  assert.deepEqual(snapshot.playlist.items, items.slice(1));
  const endedRevision = snapshot.mediaRevision;
  snapshot = await apply({ type: "playlistEnded", mediaRevision: endedRevision });
  assert.equal(snapshot.media.aid, 2);
  assert.equal(snapshot.playlist.revision, 2);
  assert.equal(snapshot.mediaRevision, endedRevision + 1);
  assert.equal(snapshot.waitingForReady, true);
  send(host, { type: "playlistEnded", mediaRevision: endedRevision });
  assert.equal((await nextError(host)).code, "media_changed");
  snapshot = await apply({ type: "ready", ready: true, mediaRevision: snapshot.mediaRevision });
  assert.equal(snapshot.playing, true);

  snapshot = await apply({ type: "playlistPlay", revision: 2, mediaRevision: snapshot.mediaRevision, index: 0 });
  assert.equal(snapshot.media.aid, 3);
  assert.deepEqual(snapshot.playlist.items.map(item => item.media.aid), [4]);
  assert.equal(snapshot.playlist.revision, 3);
  snapshot = await apply({ type: "playlistEnded", mediaRevision: snapshot.mediaRevision });
  assert.equal(snapshot.media.aid, 4, "the remaining queue item is sliced exactly once");
  snapshot = await apply({ type: "playlistEnded", mediaRevision: snapshot.mediaRevision });
  assert.equal(snapshot.media.aid, 4, "stopping does not replace the last media");
  assert.equal(snapshot.playlist.finished, true);
  assert.equal(snapshot.playlist.items.length, 0);
  const stoppedVersion = snapshot.version;
  send(host, { type: "playlistEnded", mediaRevision: snapshot.mediaRevision });
  await new Promise(resolve => setTimeout(resolve, 20));
  assert.equal(host.messages.some(value => value.type === "snapshot" && value.snapshot.version > stoppedVersion), false, "duplicate natural end is idempotent");
  host.socket.close();
});

test("legacy select consumes matching playlist metadata and leaves the other waiting items in order", async () => {
  const { host, welcome } = await createRoom();
  const items = [
    { media: { episodeId: 10, cid: 100, aid: 1000 }, title: "Episode metadata" },
    { media: { cid: 200 }, title: "Next" },
    { media: { bvid: "BV1234567890", aid: 3000 }, title: "Last" },
  ];
  send(host, { type: "playlistSet", revision: 0, items, autoplay: true });
  const set = await message(host, value => value.type === "snapshot" && value.snapshot.playlist.revision === 1);
  send(host, { type: "select", media: { cid: 100 } });
  const selected = await message(host, value => value.type === "snapshot" && value.snapshot.version > set.snapshot.version);
  assert.equal(selected.snapshot.playlist.current.title, "Episode metadata");
  assert.deepEqual(selected.snapshot.playlist.items, items.slice(1));
  assert.equal(selected.snapshot.mediaRevision, 1);
  assert.equal(selected.snapshot.playlist.revision, 2);
  host.socket.close();
});

test("normal selections retain an appended queue through replacement, and ended advances without playlist current metadata", async () => {
  const { host, welcome } = await createRoom();
  send(host, { type: "select", media: { aid: 10 } });
  const firstSelection = await message(host, value => value.type === "snapshot" && value.snapshot.media?.aid === 10);
  send(host, { type: "playlistSet", revision: 0, items: [{ media: { aid: 10 }, title: "Duplicate current" }], autoplay: true });
  assert.equal((await nextError(host)).code, "playlist_duplicate");

  const items = [{ media: { aid: 20 }, title: "Queued one" }, { media: { aid: 30 }, title: "Queued two" }];
  send(host, { type: "playlistSet", revision: 0, items, autoplay: true });
  const queued = await message(host, value => value.type === "snapshot" && value.snapshot.playlist.revision === 1);
  assert.equal(queued.snapshot.playlist.current, null);
  assert.equal(queued.snapshot.media.aid, 10);

  send(host, { type: "select", media: { aid: 99 } });
  const replaced = await message(host, value => value.type === "snapshot" && value.snapshot.version > queued.snapshot.version);
  assert.equal(replaced.snapshot.playlist.current, null);
  assert.deepEqual(replaced.snapshot.playlist.items, items);
  send(host, { type: "playlistEnded", mediaRevision: replaced.snapshot.mediaRevision });
  const advanced = await message(host, value => value.type === "snapshot" && value.snapshot.version > replaced.snapshot.version);
  assert.equal(advanced.snapshot.media.aid, 20);
  assert.equal(advanced.snapshot.playlist.current.title, "Queued one");
  assert.deepEqual(advanced.snapshot.playlist.items, items.slice(1));
  assert.ok(advanced.snapshot.mediaRevision > firstSelection.snapshot.mediaRevision);
  host.socket.close();
});

test("finished remains set until playback restarts, and replayed media can end again with autoplay disabled", async () => {
  const { host, welcome } = await createRoom();
  let version = welcome.snapshot.version;
  const apply = async command => {
    send(host, command);
    const result = await message(host, value => (value.type === "snapshot" && value.snapshot.version > version) || value.type === "error");
    assert.equal(result.type, "snapshot", `${command.type} failed: ${result.code}`);
    version = result.snapshot.version;
    return result.snapshot;
  };
  let snapshot = await apply({
    type: "playlistSet", revision: 0, autoplay: false, start: true,
    items: [{ media: { aid: 1 }, title: "Current" }, { media: { aid: 2 }, title: "Waiting" }],
  });
  snapshot = await apply({ type: "ready", ready: true, mediaRevision: snapshot.mediaRevision });
  assert.equal(snapshot.playing, true);
  const mediaRevision = snapshot.mediaRevision;

  snapshot = await apply({ type: "playlistEnded", mediaRevision });
  assert.equal(snapshot.playlist.finished, true);
  assert.equal(snapshot.media.aid, 1);
  assert.equal(snapshot.playlist.items[0].media.aid, 2);

  snapshot = await apply({ type: "play" });
  assert.equal(snapshot.playing, true);
  assert.equal(snapshot.playlist.finished, false);
  snapshot = await apply({ type: "playlistEnded", mediaRevision });
  assert.equal(snapshot.playlist.finished, true, "a second natural end of the replay is processed");
  assert.equal(snapshot.media.aid, 1);
  assert.equal(snapshot.playlist.items[0].media.aid, 2, "autoplay false still requires explicit continuation");

  snapshot = await apply({ type: "playlistSet", revision: snapshot.playlist.revision, items: snapshot.playlist.items, autoplay: true });
  assert.equal(snapshot.playlist.finished, true, "editing a stopped queue does not itself resume playback");
  snapshot = await apply({ type: "play" });
  assert.equal(snapshot.playlist.finished, false);
  snapshot = await apply({ type: "playlistEnded", mediaRevision });
  assert.equal(snapshot.media.aid, 2);
  assert.equal(snapshot.playlist.finished, false);
  host.socket.close();
});

test("playlist rejects duplicates and unsafe covers while a maximum valid set fits old snapshot limits", async () => {
  const { host, welcome } = await createRoom();
  const invalid = (items, requestType = "playlistSet") => send(host, { type: requestType, revision: 0, items, autoplay: true });
  invalid([{ media: { cid: 1, aid: 1 }, title: "A" }, { media: { cid: 1 }, title: "B" }]);
  assert.equal((await nextError(host)).code, "playlist_duplicate");
  invalid([{ media: { aid: 1 }, title: "A", cover: "https://evil.example/a.jpg" }]);
  assert.equal((await nextError(host)).code, "playlist_invalid");
  const items = Array.from({ length: 20 }, (_, index) => ({
    media: { aid: index + 1 }, title: "😀".repeat(40),
    cover: `https://i0.hdslb.com/bfs/archive/${String(index).padStart(2, "0")}${"x".repeat(153)}.jpg`,
  }));
  send(host, { type: "playlistSet", revision: 0, items, autoplay: true });
  const snapshot = await message(host, value => value.type === "snapshot" && value.snapshot.playlist.revision === 1);
  assert.ok(new TextEncoder().encode(JSON.stringify(snapshot)).byteLength < 16 * 1024);
  assert.ok(new TextEncoder().encode(JSON.stringify({ type: "playlistSet", revision: 0, items, autoplay: true })).byteLength > 4096);
  host.socket.close();
});

test("only host readiness and buffering gate playback and explicit pause clears intent", async () => {
  const { host, welcome } = await createRoom();
  const { guest } = await join(welcome.roomCode);
  send(host, { type: "select", media: { aid: 123 } });
  await message(host, value => value.type === "snapshot" && value.snapshot.media?.aid === 123);
  send(host, { type: "play" });
  const waiting = await message(host, value => value.type === "snapshot" && value.snapshot.waitingForReady);
  assert.equal(waiting.snapshot.playing, false);
  send(host, { type: "ready", ready: true });
  const started = await message(host, value => value.type === "snapshot" && value.snapshot.host.ready);
  assert.equal(started.snapshot.playing, true);
  assert.equal(started.snapshot.guests[0].ready, false);
  assert.equal(started.snapshot.waitingForReady, false);
  let version = started.snapshot.version;
  const apply = async (peer, command) => {
    send(peer, command);
    const result = await message(host, value => value.type === "snapshot" && value.snapshot.version > version);
    version = result.snapshot.version;
    return result.snapshot;
  };
  let snapshot = await apply(host, { type: "ready", ready: false });
  assert.equal(snapshot.playing, false);
  assert.equal(snapshot.waitingForReady, true);
  send(guest, { type: "ready", ready: true });
  snapshot = (await message(host, value => value.type === "snapshot" && value.snapshot.version > version)).snapshot;
  version = snapshot.version;
  assert.equal(snapshot.playing, false);
  snapshot = await apply(host, { type: "ready", ready: true });
  assert.equal(snapshot.playing, true);
  snapshot = await apply(host, { type: "buffering", buffering: true });
  assert.equal(snapshot.playing, false);
  assert.equal(snapshot.waitingForReady, true);
  snapshot = await apply(guest, { type: "buffering", buffering: false });
  assert.equal(snapshot.playing, false);
  assert.equal(snapshot.waitingForReady, true);
  snapshot = await apply(host, { type: "buffering", buffering: false });
  assert.equal(snapshot.playing, true);
  snapshot = await apply(host, { type: "buffering", buffering: true });
  const pausedPosition = snapshot.positionSeconds;
  snapshot = await apply(host, { type: "pause" });
  assert.equal(snapshot.waitingForReady, false);
  snapshot = await apply(host, { type: "buffering", buffering: false });
  assert.equal(snapshot.playing, false);
  assert.equal(snapshot.waitingForReady, false);
  assert.equal(snapshot.positionSeconds, pausedPosition);
  guest.socket.close();
  host.socket.close();
});

test("guest join, readiness, buffering, reconnect and departure preserve the advancing host timeline", async () => {
  await mf.dispose();
  mf = await createMiniflare({ testClock: true });
  const { host, welcome } = await createRoom();
  const rooms = await mf.getDurableObjectNamespace("ROOMS");
  const room = rooms.get(rooms.idFromName(welcome.roomCode));
  const baseline = Date.now();
  const advance = seconds => room.fetch(`https://room.internal/__test/advance?time=${baseline + seconds * 1000}`);
  await advance(0);
  let version = welcome.snapshot.version;
  const apply = async (peer, command) => {
    send(peer, command);
    const result = await message(host, value => value.type === "snapshot" && value.snapshot.version > version);
    version = result.snapshot.version;
    return result.snapshot;
  };
  const check = (snapshot, seconds) => {
    assert.equal(snapshot.playing, true);
    assert.equal(snapshot.waitingForReady, false);
    assert.equal(snapshot.positionSeconds, 40 + seconds * 1.5);
  };
  await apply(host, { type: "select", media: { aid: 123 } });
  await apply(host, { type: "ready", ready: true });
  check(await apply(host, { type: "sync", media: { aid: 123 }, positionSeconds: 40, rate: 1.5, playing: true }), 0);
  await advance(2);
  const { guest, welcome: joined } = await join(welcome.roomCode);
  check(joined.snapshot, 2);
  version = joined.snapshot.version;
  await advance(3);
  check(await apply(guest, { type: "ready", ready: false }), 3);
  await advance(4);
  const buffering = await apply(guest, { type: "buffering", buffering: true });
  check(buffering, 4);
  assert.equal(buffering.guests[0].buffering, true);
  await advance(5);
  check(await apply(guest, { type: "ready", ready: true }), 5);
  await advance(6);
  check(await apply(guest, { type: "buffering", buffering: false }), 6);
  await advance(7);
  const { guest: resumed, welcome: rejoined } = await join(welcome.roomCode, joined.clientId);
  check(rejoined.snapshot, 7);
  assert.equal(rejoined.memberId, joined.memberId);
  assert.equal(rejoined.clientId, joined.clientId);
  assert.equal(rejoined.snapshot.guests[0].ready, false);
  version = rejoined.snapshot.version;
  guest.socket.close();
  await advance(8);
  resumed.socket.close();
  const disconnected = await message(host, value => value.type === "snapshot" && value.snapshot.version > version);
  check(disconnected.snapshot, 8);
  assert.equal(disconnected.snapshot.guests[0].online, false);
  await advance(9);
  const { guest: recovered, welcome: recoveredWelcome } = await join(welcome.roomCode, joined.clientId);
  check(recoveredWelcome.snapshot, 9);
  version = recoveredWelcome.snapshot.version;
  await advance(10);
  const left = await apply(recovered, { type: "leave" });
  check(left, 10);
  assert.equal(left.guests.length, 0);
  host.socket.close();
});

test("hibernation reconciliation preserves host anchors and pending intent when only guests disappeared", async () => {
  for (const playing of [false, true]) {
    const baseline = Date.now() - 5000;
    let state = {
      roomCode: "r".repeat(22), createdAt: baseline, version: 7, media: { aid: 123 },
      positionSeconds: 40, rate: 1.5, playing, startRequested: !playing, anchorAt: baseline,
      members: [
        { role: "host", memberId: "host", socketId: "host-socket", online: true, ready: playing, buffering: false },
        { role: "guest", memberId: "guest", socketId: "lost-socket", online: true, ready: true, buffering: true },
      ],
    };
    const pending = [];
    const ctx = {
      getWebSockets: () => [{ deserializeAttachment: () => ({ memberId: "host", socketId: "host-socket" }) }],
      blockConcurrencyWhile: action => pending.push(action()),
      storage: {
        sql: { exec: (sql, payload) => {
          if (sql.startsWith("SELECT")) return { toArray: () => [{ payload: JSON.stringify(state) }] };
          if (payload) state = JSON.parse(payload);
        } },
        setAlarm: async () => {},
      },
    };
    new CloudRoom(ctx, {});
    await Promise.all(pending);
    assert.equal(state.playing, playing);
    assert.equal(state.startRequested, !playing);
    assert.equal(state.anchorAt, baseline);
    assert.equal(state.positionSeconds, 40);
    assert.equal(state.members[0].online, true);
    assert.equal(state.members[1].online, false);
    assert.equal(state.members[1].ready, false);
    assert.equal(state.members[1].buffering, false);
    assert.equal(state.version, 8);
  }
});

test("chat is shared only as chat data and protocol fields cannot carry secrets", async () => {
  const { host, welcome } = await createRoom();
  const { guest, welcome: guestWelcome } = await join(welcome.roomCode);
  send(guest, { type: "chat", nickname: "Guest", text: "hello" });
  const chat = await message(host, value => value.type === "chat");
  assert.deepEqual(Object.keys(chat).sort(), ["memberId", "nickname", "role", "sentAtUnixMs", "text", "type"]);
  assert.equal(chat.text, "hello");
  assert.equal(chat.memberId, guestWelcome.memberId);
  send(guest, { type: "chat", nickname: "Guest", text: "x", sessionSecret: "must-not-be-accepted" });
  assert.equal((await nextError(guest)).code, "unexpected_field");
  guest.socket.close();
  host.socket.close();
});

test("reconnect replaces a stale socket and its later close cannot mark the member offline", async () => {
  const { host, welcome } = await createRoom();
  const { guest: oldGuest, welcome: prior } = await join(welcome.roomCode);
  const { guest: newGuest, welcome: resumed } = await join(welcome.roomCode, prior.clientId);
  assert.equal(resumed.memberId, prior.memberId);
  assert.equal(resumed.clientId, prior.clientId);
  host.messages.length = 0;
  oldGuest.socket.close();
  send(newGuest, { type: "ping", clientTimeUnixMs: Date.now(), nonce: "reconnect-barrier" });
  assert.equal((await message(newGuest, value => value.type === "pong" && value.nonce === "reconnect-barrier")).nonce, "reconnect-barrier");
  send(host, { type: "select", media: { aid: 987 } });
  const snapshot = await message(host, value => value.type === "snapshot" && value.snapshot.media?.aid === 987);
  assert.equal(snapshot.snapshot.guests.length, 1);
  assert.equal(snapshot.snapshot.guests[0].memberId, resumed.memberId);
  assert.equal(snapshot.snapshot.guests[0].online, true);
  assert.equal(snapshot.snapshot.memberCount, 2);
  newGuest.socket.close();
  host.socket.close();
});

test("host close ends the room and later joins are unavailable", async () => {
  const { host, welcome } = await createRoom();
  send(host, { type: "close" });
  await message(host, value => value.type === "closed");
  const late = await connect(welcome.roomCode);
  assert.equal(late.response.status, 404);
});

test("host reconnect keeps its identity but requires an explicit play after disconnect", async () => {
  const { host, welcome } = await createRoom();
  send(host, { type: "select", media: { aid: 123 } });
  await message(host, value => value.type === "snapshot" && value.snapshot.media?.aid === 123);
  send(host, { type: "ready", ready: true });
  await message(host, value => value.type === "snapshot" && value.snapshot.host.ready);
  send(host, { type: "play" });
  await message(host, value => value.type === "snapshot" && value.snapshot.playing);
  const { guest } = await join(welcome.roomCode);
  host.socket.close();
  const offline = await message(guest, value => value.type === "snapshot" && !value.snapshot.host.online);
  assert.equal(offline.snapshot.playing, false);
  assert.equal(offline.snapshot.waitingForReady, false);
  const { guest: resumedHost, welcome: resumed } = await join(welcome.roomCode, welcome.clientId);
  assert.equal(resumed.role, "host");
  assert.equal(resumed.memberId, welcome.memberId);
  assert.equal(resumed.clientId, welcome.clientId);
  send(resumedHost, { type: "ready", ready: true });
  const ready = await message(resumedHost, value => value.type === "snapshot" && value.snapshot.host.ready);
  assert.equal(ready.snapshot.playing, false);
  assert.equal(ready.snapshot.waitingForReady, false);
  send(resumedHost, { type: "play" });
  await message(resumedHost, value => value.type === "snapshot" && value.snapshot.playing);
  guest.socket.close();
  resumedHost.socket.close();
});

test("room membership survives a workerd restart and resumes by clientId", async () => {
  const persistencePath = await mkdtemp(joinPath(tmpdir(), "bilicinema-miniflare-"));
  try {
    await mf.dispose();
    mf = await createMiniflare({ resourcePersistencePath: persistencePath });
    const { host, welcome } = await createRoom();
    const { guest, welcome: joined } = await join(welcome.roomCode);
    host.socket.close();
    const disconnected = await message(guest, value => value.type === "snapshot" && value.snapshot.host.online === false);
    assert.equal(disconnected.snapshot.memberCount, 1);
    await mf.dispose();

    mf = await createMiniflare({ resourcePersistencePath: persistencePath });
    const { guest: resumedGuest, welcome: resumed } = await join(welcome.roomCode, joined.clientId);
    assert.equal(resumed.role, "guest");
    assert.equal(resumed.memberId, joined.memberId);
    assert.equal(resumed.clientId, joined.clientId);
    assert.equal(resumed.snapshot.host.online, false);
    assert.equal(resumed.snapshot.memberCount, 1);
    resumedGuest.socket.close();
  } finally {
    await mf.dispose();
    await rm(persistencePath, { recursive: true, force: true });
  }
});

test("alarm expires disconnected guests without ending the room", async () => {
  await mf.dispose();
  mf = await createMiniflare({ testClock: true });
  const { host, welcome } = await createRoom();
  const { guest } = await join(welcome.roomCode);
  const rooms = await mf.getDurableObjectNamespace("ROOMS");
  const room = rooms.get(rooms.idFromName(welcome.roomCode));
  const baseline = Date.now();
  await room.fetch(`https://room.internal/__test/advance?time=${baseline}`);
  send(host, { type: "select", media: { aid: 123 } });
  await message(host, value => value.type === "snapshot" && value.snapshot.media?.aid === 123);
  send(host, { type: "ready", ready: true });
  await message(host, value => value.type === "snapshot" && value.snapshot.host.ready);
  send(host, { type: "play" });
  await message(host, value => value.type === "snapshot" && value.snapshot.playing);
  guest.socket.close();
  const disconnected = await message(host, value => value.type === "snapshot" && value.snapshot.guests[0]?.online === false);
  assert.equal(disconnected.snapshot.playing, true);
  assert.equal(disconnected.snapshot.waitingForReady, false);

  const future = baseline + 6 * 60 * 1000;
  const alarmResponse = await room.fetch(`https://room.internal/__test/advance?time=${future}&alarm=1`);
  assert.equal(alarmResponse.status, 200);
  const afterExpiry = await message(host, value => value.type === "snapshot"
    && value.snapshot.version > disconnected.snapshot.version && value.snapshot.guests.length === 0);
  assert.equal(afterExpiry.snapshot.memberCount, 1);
  assert.equal(afterExpiry.snapshot.playing, true);
  assert.equal(afterExpiry.snapshot.waitingForReady, false);
  assert.equal(afterExpiry.snapshot.positionSeconds, 6 * 60);
  host.socket.close();
});

test("host reconnect grace expires after two minutes", async () => {
  await mf.dispose();
  mf = await createMiniflare({ testClock: true });
  const { host, welcome } = await createRoom();
  const { guest } = await join(welcome.roomCode);
  const rooms = await mf.getDurableObjectNamespace("ROOMS");
  const room = rooms.get(rooms.idFromName(welcome.roomCode));
  const baseline = Date.now();
  await room.fetch(`https://room.internal/__test/advance?time=${baseline}`);
  host.socket.close();
  await message(guest, value => value.type === "snapshot" && value.snapshot.host.online === false);

  const alarmResponse = await room.fetch(`https://room.internal/__test/advance?time=${baseline + 2 * 60 * 1000 + 1}&alarm=1`);
  assert.equal(alarmResponse.status, 200);
  await message(guest, value => value.type === "closed");
  assert.equal((await connect(welcome.roomCode)).response.status, 404);
});

test("24-hour room expiry closes an online room", async () => {
  await mf.dispose();
  mf = await createMiniflare({ testClock: true });
  const { host, welcome } = await createRoom();
  const rooms = await mf.getDurableObjectNamespace("ROOMS");
  const room = rooms.get(rooms.idFromName(welcome.roomCode));
  const future = Date.now() + 24 * 60 * 60 * 1000 + 1;
  const alarmResponse = await room.fetch(`https://room.internal/__test/advance?time=${future}&alarm=1`);
  assert.equal(alarmResponse.status, 200);
  await message(host, value => value.type === "closed");
  assert.equal((await connect(welcome.roomCode)).response.status, 404);
});

test("cloud room creation admission returns 429 after the configured limit", async () => {
  await mf.dispose();
  mf = await createMiniflare({ bindings: { CLOUD_CREATE_RATE_LIMIT: "1" } });
  const registryNamespace = await mf.getDurableObjectNamespace("REGISTRY");
  const registry = registryNamespace.get(registryNamespace.idFromName("bilicinema-router-v1"));
  const request = () => registry.fetch("https://registry.internal/cloud-create", {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ ipHash: "a".repeat(64) }),
  });
  assert.equal((await request()).status, 200);
  const limited = await request();
  assert.equal(limited.status, 429);
  assert.equal((await limited.json()).error, "create_rate_limited");
});

test("new rooms reject a foreign browser origin and invalid room codes", async () => {
  const foreignOrigin = await mf.dispatchFetch("http://localhost/v2/ws", {
    headers: { upgrade: "websocket", origin: "https://attacker.example" },
  });
  assert.equal(foreignOrigin.status, 403);
  const invalidRoom = await mf.dispatchFetch("http://localhost/v2/ws?room=short", {
    headers: { upgrade: "websocket" },
  });
  assert.equal(invalidRoom.status, 400);
});
