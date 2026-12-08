// HorizonOnline Cloudflare Worker (single-file, KV-backed presence)
//
// 1) Create a free Workers KV namespace named HORIZON_PRESENCE.
// 2) Bind it to this Worker as the variable HORIZON_PRESENCE in the Workers dashboard.
// 3) Deploy this file as a Cloudflare Worker.
// 4) The HorizonLoader client uses its built-in endpoint and sends the required client header automatically.
// 5) Requests without the required X-Horizon-Client header are rejected with HTTP 403.
//
// The worker stores only anonymous GUID session IDs and the last-seen timestamp.
// It keeps one KV JSON document and returns active sessions from the last 120 seconds.
//
// Cloudflare KV is eventually consistent, so the displayed number is intentionally an
// approximate live-presence count rather than an authoritative player list.

const SESSION_TTL_MS = 120000;
const REQUIRED_CLIENT_HEADER = "HorizonLoader-Client-2026";
const CLIENT_HEADER_NAME = "X-Horizon-Client";

function corsHeaders() {
  return {
    "Access-Control-Allow-Origin": "*",
    "Access-Control-Allow-Headers": "content-type, x-horizon-client",
    "Access-Control-Allow-Methods": "POST, OPTIONS, GET"
  };
}

function json(data, status = 200) {
  return new Response(JSON.stringify(data), {
    status,
    headers: {
      "content-type": "application/json; charset=utf-8",
      ...corsHeaders()
    }
  });
}

function hasRequiredClientHeader(request) {
  return request.headers.get(CLIENT_HEADER_NAME) === REQUIRED_CLIENT_HEADER;
}

function isValidSessionId(value) {
  return typeof value === "string" &&
    /^[0-9a-f]{32}$/i.test(value);
}

async function readSessions(env) {
  try {
    const value = await env.HORIZON_PRESENCE.get("sessions", "json");
    return value && typeof value === "object" ? value : {};
  } catch {
    return {};
  }
}

function getRoleTimestamps(entry) {
  const legacyLastSeen = entry && Number.isFinite(entry.lastSeen)
    ? entry.lastSeen
    : 0;
  const hasRoleTimestamps = entry &&
    (Number.isFinite(entry.launcherLastSeen) || Number.isFinite(entry.gameLastSeen));

  return {
    launcherLastSeen: hasRoleTimestamps
      ? (Number.isFinite(entry.launcherLastSeen) ? entry.launcherLastSeen : 0)
      : (entry?.mode === "game" ? 0 : legacyLastSeen),
    gameLastSeen: hasRoleTimestamps
      ? (Number.isFinite(entry.gameLastSeen) ? entry.gameLastSeen : 0)
      : (entry?.mode === "game" ? legacyLastSeen : 0)
  };
}

function makeSessionEntry(launcherLastSeen, gameLastSeen) {
  return {
    lastSeen: Math.max(launcherLastSeen, gameLastSeen),
    mode: gameLastSeen > launcherLastSeen ? "game" : "launcher",
    launcherLastSeen,
    gameLastSeen
  };
}

function pruneExpiredSessions(sessions, now) {
  for (const [id, entry] of Object.entries(sessions)) {
    const timestamps = getRoleTimestamps(entry);
    const launcherLastSeen =
      now - timestamps.launcherLastSeen <= SESSION_TTL_MS ? timestamps.launcherLastSeen : 0;
    const gameLastSeen =
      now - timestamps.gameLastSeen <= SESSION_TTL_MS ? timestamps.gameLastSeen : 0;

    if (launcherLastSeen === 0 && gameLastSeen === 0) {
      delete sessions[id];
    } else {
      sessions[id] = makeSessionEntry(launcherLastSeen, gameLastSeen);
    }
  }
}

function countActiveSessions(sessions, now) {
  let onlineCount = 0;
  let inGameCount = 0;

  for (const entry of Object.values(sessions)) {
    const timestamps = getRoleTimestamps(entry);
    const launcherActive = now - timestamps.launcherLastSeen <= SESSION_TTL_MS &&
      timestamps.launcherLastSeen > 0;
    const gameActive = now - timestamps.gameLastSeen <= SESSION_TTL_MS &&
      timestamps.gameLastSeen > 0;

    if (launcherActive || gameActive)
      onlineCount++;
    if (gameActive)
      inGameCount++;
  }

  return { onlineCount, inGameCount };
}

async function handleLeave(request, env) {
  let payload = null;
  try {
    payload = await request.json();
  } catch {
    return json({ ok: false, error: "invalid_json" }, 400);
  }

  const sessionId = payload?.sessionId;
  const mode = payload?.mode === "game" ? "game" : "launcher";
  if (!isValidSessionId(sessionId))
    return json({ ok: false, error: "invalid_session_id" }, 400);

  let stored = null;
  try {
    // Preserve other users if KV is temporarily unavailable; do not treat a read error as {}.
    stored = await env.HORIZON_PRESENCE.get("sessions", "json");
  } catch {
    return json({ ok: false, error: "kv_unavailable" }, 503);
  }

  const now = Date.now();
  const sessions = stored && typeof stored === "object" ? stored : {};
  pruneExpiredSessions(sessions, now);

  const previous = getRoleTimestamps(sessions[sessionId]);
  const existed = mode === "game"
    ? previous.gameLastSeen > 0
    : previous.launcherLastSeen > 0;
  const launcherLastSeen = mode === "launcher" ? 0 : previous.launcherLastSeen;
  const gameLastSeen = mode === "game" ? 0 : previous.gameLastSeen;

  if (launcherLastSeen === 0 && gameLastSeen === 0) {
    delete sessions[sessionId];
  } else {
    sessions[sessionId] = makeSessionEntry(launcherLastSeen, gameLastSeen);
  }

  try {
    if (Object.keys(sessions).length === 0) {
      await env.HORIZON_PRESENCE.delete("sessions");
    } else {
      await env.HORIZON_PRESENCE.put(
        "sessions",
        JSON.stringify(sessions),
        { expirationTtl: 180 }
      );
    }
  } catch {
    return json({ ok: false, error: "kv_unavailable" }, 503);
  }

  return json({
    ok: true,
    left: existed,
    ...countActiveSessions(sessions, now)
  });
}

async function handleHeartbeat(request, env) {
  let payload = null;

  if (request.method === "GET") {
    const url = new URL(request.url);
    payload = {
      sessionId: url.searchParams.get("sessionId"),
      mode: url.searchParams.get("mode")
    };
  } else {
    try {
      payload = await request.json();
    } catch {
      return json({ ok: false, error: "invalid_json" }, 400);
    }
  }

  const sessionId = payload?.sessionId;
  const mode = payload?.mode === "game" ? "game" : "launcher";

  if (!isValidSessionId(sessionId))
    return json({ ok: false, error: "invalid_session_id" }, 400);

  const now = Date.now();
  const sessions = await readSessions(env);
  pruneExpiredSessions(sessions, now);

  const previous = getRoleTimestamps(sessions[sessionId]);
  const launcherLastSeen = mode === "launcher" ? now : previous.launcherLastSeen;
  const gameLastSeen = mode === "game" ? now : previous.gameLastSeen;
  sessions[sessionId] = makeSessionEntry(launcherLastSeen, gameLastSeen);

  try {
    await env.HORIZON_PRESENCE.put(
      "sessions",
      JSON.stringify(sessions),
      { expirationTtl: 180 }
    );
  } catch {
    return json({ ok: false, error: "kv_unavailable", onlineCount: 0, inGameCount: 0 }, 503);
  }

  return json({
    ok: true,
    ...countActiveSessions(sessions, now)
  });
}

export default {
  async fetch(request, env) {
    if (!hasRequiredClientHeader(request))
      return json({ ok: false, error: "forbidden" }, 403);

    if (request.method === "OPTIONS")
      return new Response(null, { status: 204, headers: corsHeaders() });

    const url = new URL(request.url);

    if (url.pathname === "/heartbeat" || url.pathname === "/heartbeat/") {
      if (request.method !== "POST" && request.method !== "GET")
        return json({ ok: false, error: "method_not_allowed" }, 405);

      return handleHeartbeat(request, env);
    }

    if (url.pathname === "/leave" || url.pathname === "/leave/") {
      if (request.method !== "POST")
        return json({ ok: false, error: "method_not_allowed" }, 405);

      return handleLeave(request, env);
    }

    if (url.pathname === "/" && request.method === "GET") {
      return json({
        ok: true,
        service: "HorizonOnline",
        endpoint: "/heartbeat",
        leaveEndpoint: "/leave",
        heartbeatSeconds: 60,
        activeWindowSeconds: 120
      });
    }

    return json({ ok: false, error: "not_found" }, 404);
  }
};
