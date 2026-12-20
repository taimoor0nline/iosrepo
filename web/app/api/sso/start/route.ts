import { NextResponse } from "next/server";
import { beginSso, ssoConfig } from "../../../../lib/federated";

export async function GET() {
  const config = ssoConfig();
  if (!config)
    return new NextResponse("Federation unavailable", { status: 404 });
  const flow = beginSso(config);
  const response = NextResponse.redirect(flow.url, 303);
  response.headers.set("Cache-Control", "no-store");
  response.headers.set("Referrer-Policy", "no-referrer");
  response.cookies.set("axonforge_sso", flow.cookie, {
    httpOnly: true,
    secure: config.secure,
    sameSite: "lax",
    path: "/api/sso/callback",
    maxAge: 300,
  });
  return response;
}
