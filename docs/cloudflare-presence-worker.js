// HorizonOnline Cloudflare Worker (single-file, KV-backed presence)
//
// 1) Create a free Workers KV namespace named HORIZON_PRESENCE.
// 2) Bind it to this Worker as the variable HORIZON_PRESENCE in the Workers dashboard.
// 3) Deploy this file as a Cloudflare Worker.
// 4) Copy the Worker URL into HorizonLoader -> Settings -> Horizon presence endpoint.
// 5) Leave the field blank at any time to disable network presence and use local/offline mode.
//
// The worker stores only anonymous GUID session IDs and the last-seen timestamp.
// It keeps one KV JSON document and returns active sessions from the last 120 seconds.
//
// Cloudflare KV is eventually consistent, so the displayed number is intentionally an
// approximate live-presence count rather than an authoritative player list.

const SESSION_TTL_MS = 120000;

function corsHeaders() {
  return {
    "Access-Control-Allow-Origin": "*",
    "Access-Control-Allow-Headers": "content-type",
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

  for (const [id, entry] of Object.entries(sessions)) {
    if (!entry || typeof entry.lastSeen !== "number" || now - entry.lastSeen > SESSION_TTL_MS)
      delete sessions[id];
  }

  sessions[sessionId] = {
    lastSeen: now,
    mode
  };

  try {
    await env.HORIZON_PRESENCE.put(
      "sessions",
      JSON.stringify(sessions),
      { expirationTtl: 180 }
    );
  } catch {
    return json({ ok: false, error: "kv_unavailable", onlineCount: 0, inGameCount: 0 }, 503);
  }

  let onlineCount = 0;
  let inGameCount = 0;

  for (const entry of Object.values(sessions)) {
    if (!entry || typeof entry.lastSeen !== "number" || now - entry.lastSeen > SESSION_TTL_MS)
      continue;

    onlineCount++;
    if (entry.mode === "game")
      inGameCount++;
  }

  return json({
    ok: true,
    onlineCount,
    inGameCount
  });
}

export default {
  async fetch(request, env) {
    if (request.method === "OPTIONS")
      return new Response(null, { status: 204, headers: corsHeaders() });

    const url = new URL(request.url);

    if (url.pathname === "/heartbeat" || url.pathname === "/heartbeat/") {
      if (request.method !== "POST" && request.method !== "GET")
        return json({ ok: false, error: "method_not_allowed" }, 405);

      return handleHeartbeat(request, env);
    }

    if (url.pathname === "/" && request.method === "GET") {
      return json({
        ok: true,
        service: "HorizonOnline",
        endpoint: "/heartbeat",
        heartbeatSeconds: 60,
        activeWindowSeconds: 120
      });
    }

    return json({ ok: false, error: "not_found" }, 404);
  }
};
