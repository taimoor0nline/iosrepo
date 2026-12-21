import { NextRequest, NextResponse } from "next/server";
import {
  gatewayBody,
  sessionFromBody,
  permitted,
  safeOrigin,
  requestLimit,
} from "../../../../lib/gateway";

const cookie = "axonforge_session";
const json = (message: string, status: number) =>
  NextResponse.json(
    { title: message },
    { status, headers: { "Cache-Control": "no-store" } },
  );
async function handler(
  req: NextRequest,
  ctx: { params: Promise<{ path: string[] }> },
) {
  const { path: parts } = await ctx.params;
  const path = parts.join("/");
  if (!permitted(req.method, path)) return json("Route not available", 404);
  if (
    !safeOrigin(
      req.method,
      req.headers.get("origin"),
      process.env.AXONFORGE_WEB_ORIGIN || req.nextUrl.origin,
    )
  )
    return json("Invalid request origin", 403);
  const login = path === "identity/login",
    reset = path === "identity/password/reset",
    recovery = path === "identity/password/recovery-request";
  const anonymous =
    login || reset || recovery || path === "identity/invitations/accept";
  const issuesSession = login || path === "identity/workspaces/switch";
  const token = req.cookies.get(cookie)?.value;
  if (!anonymous && !token) return json("Sign in required", 401);
  const secure =
    !(
      process.env.AXONFORGE_INSECURE_LOCAL_COOKIE === "true" &&
      ["127.0.0.1", "localhost"].includes(req.nextUrl.hostname)
    ) && process.env.NODE_ENV === "production";
  const options = {
    httpOnly: true,
    sameSite: "strict" as const,
    secure,
    path: "/",
  };
  const headers: Record<string, string> = { Accept: "application/json" };
  if (!anonymous && token) headers.Authorization = "Bearer " + token;
  let body: string | undefined;
  if (req.method === "POST" || req.method === "PUT") {
    const limit = requestLimit(req.method, path);
    const declared = Number(req.headers.get("content-length") || "0");
    if (!Number.isSafeInteger(declared) || declared < 0 || declared > limit)
      return json("Request too large", 413);
    const reader = req.body?.getReader();
    const decoder = new TextDecoder("utf-8", { fatal: true });
    let size = 0;
    body = "";
    try {
      if (reader)
        for (;;) {
          const { done, value } = await reader.read();
          if (done) break;
          size += value.byteLength;
          if (size > limit) {
            await reader.cancel();
            return json("Request too large", 413);
          }
          body += decoder.decode(value, { stream: true });
        }
      body += decoder.decode();
    } catch {
      return json("Invalid request body", 400);
    } finally {
      reader?.releaseLock();
    }
    if (body) headers["Content-Type"] = "application/json";
  }
  const base = process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080";
  let upstream: Response;
  try {
    upstream = await fetch(
      base.replace(/\/$/, "") + "/api/v1/" + path + req.nextUrl.search,
      {
        method: req.method,
        headers,
        body,
        cache: "no-store",
        redirect: "error",
        signal: AbortSignal.any([req.signal, AbortSignal.timeout(25000)]),
      },
    );
  } catch {
    return json("Application API unavailable", 503);
  }
  let raw: string;
  try {
    // Leave room for a full 10,000-entry export. Session responses are much smaller.
    raw = await gatewayBody(
      upstream,
      issuesSession ? 16 * 1024 : 32 * 1024 * 1024,
    );
    if (issuesSession && upstream.ok) {
      const { token, expires } = sessionFromBody(raw);
      const response = json(login ? "Signed in" : "Workspace switched", 200);
      response.cookies.set(cookie, token, { ...options, expires });
      return response;
    }
  } catch {
    // Never pass an intermediary's HTML or a partial response through the application origin.
    if (upstream.ok) return json("Invalid application API response", 502);
    raw = JSON.stringify({ title: "Application API request failed" });
  }
  const response = new NextResponse(raw || null, {
    status: upstream.status,
    headers: {
      "Cache-Control": "no-store",
      "Content-Type":
        upstream.headers
          .get("content-type")
          ?.split(";")[0]
          .trim()
          .toLowerCase() === "application/problem+json"
          ? "application/problem+json"
          : "application/json",
    },
  });
  const retryAfter = upstream.headers.get("retry-after");
  if (upstream.status === 429 && retryAfter && /^[0-9]{1,6}$/.test(retryAfter))
    response.headers.set("Retry-After", retryAfter);
  if (
    (!anonymous && upstream.status === 401) ||
    (upstream.ok &&
      [
        "identity/logout",
        "identity/password/change",
        "identity/password/reset",
      ].includes(path))
  )
    response.cookies.set(cookie, "", { ...options, maxAge: 0 });
  return response;
}
export const GET = handler;
export const POST = handler;
export const PUT = handler;
export const DELETE = handler;
