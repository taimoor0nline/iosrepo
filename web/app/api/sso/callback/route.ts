import { NextRequest, NextResponse } from "next/server";
import {
  boundedJson,
  ssoConfig,
  verifyCallback,
} from "../../../../lib/federated";

export async function GET(req: NextRequest) {
  const config = ssoConfig();
  if (!config)
    return new NextResponse("Federation unavailable", { status: 404 });
  const finish = (ok: boolean) => {
    // Finish on a same-site document before navigating to the protected shell:
    // Strict session cookies may be omitted during a cross-site redirect chain.
    const response = ok
      ? new NextResponse(
          '<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>AxonForge sign-in</title><main><h1>Signed in</h1><a href="/profile">Continue to AxonForge</a></main></html>',
          {
            status: 200,
            headers: {
              "Content-Type": "text/html; charset=utf-8",
              "Content-Security-Policy":
                "default-src 'none'; frame-ancestors 'none'; base-uri 'none'",
              "X-Content-Type-Options": "nosniff",
            },
          },
        )
      : NextResponse.redirect(config.origin + "/login?sso=failed", 303);
    response.headers.set("Cache-Control", "no-store");
    response.headers.set("Referrer-Policy", "no-referrer");
    response.cookies.set("axonforge_sso", "", {
      httpOnly: true,
      secure: config.secure,
      sameSite: "lax",
      path: "/api/sso/callback",
      maxAge: 0,
    });
    return response;
  };
  const flow = verifyCallback(
    req.cookies.get("axonforge_sso")?.value,
    req.nextUrl.searchParams,
  );
  if (!flow) return finish(false);
  try {
    const tokenResponse = await fetch(config.token, {
      method: "POST",
      cache: "no-store",
      redirect: "error",
      signal: AbortSignal.timeout(5000),
      headers: {
        "Content-Type": "application/x-www-form-urlencoded",
        Accept: "application/json",
      },
      body: new URLSearchParams({
        grant_type: "authorization_code",
        code: flow.code,
        redirect_uri: config.callback,
        client_id: config.clientId,
        code_verifier: flow.verifier,
      }),
    });
    const provider = (await boundedJson(tokenResponse)) as {
      access_token?: unknown;
      token_type?: unknown;
    };
    if (
      typeof provider.access_token !== "string" ||
      !/^[\x21-\x7e]{16,8192}$/.test(provider.access_token) ||
      typeof provider.token_type !== "string" ||
      provider.token_type.toLowerCase() !== "bearer"
    )
      return finish(false);
    // The API performs introspection, local RBAC and single-use redemption; the
    // browser never receives an upstream token or accepts provider identity claims.
    const api = (
      process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080"
    ).replace(/\/$/, "");
    const exchange = await fetch(api + "/api/v1/identity/federated-exchange", {
      method: "POST",
      cache: "no-store",
      redirect: "error",
      signal: AbortSignal.timeout(8000),
      headers: {
        "Content-Type": "application/json",
        Accept: "application/json",
      },
      body: JSON.stringify({ accessToken: provider.access_token }),
    });
    const session = (await boundedJson(exchange)) as {
      token?: unknown;
      expiresAt?: unknown;
    };
    const expires = new Date(
      typeof session.expiresAt === "string" ? session.expiresAt : "",
    );
    if (
      typeof session.token !== "string" ||
      !/^[\x21-\x7e]{16,512}$/.test(session.token) ||
      !Number.isFinite(expires.valueOf()) ||
      expires <= new Date() ||
      expires.valueOf() > Date.now() + 310000
    )
      return finish(false);
    const response = finish(true);
    response.cookies.set("axonforge_session", session.token, {
      httpOnly: true,
      secure: config.secure,
      sameSite: "strict",
      path: "/",
      expires,
    });
    return response;
  } catch {
    return finish(false);
  }
}
