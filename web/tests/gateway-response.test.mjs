import assert from "node:assert/strict";
import test from "node:test";
import { gatewayBody, sessionFromBody } from "../lib/gateway.ts";

const json = { "content-type": "application/json; charset=utf-8" };

test("gateway accepts JSON, RFC problem details and empty responses only", async () => {
  const details = new Response('{"title":"Limit"}', {
    status: 429,
    headers: { "content-type": "application/problem+json" },
  });
  assert.equal(await gatewayBody(details, 1024), '{"title":"Limit"}');
  assert.equal(
    await gatewayBody(new Response(null, { status: 204 }), 1024),
    "",
  );
  assert.equal(
    await gatewayBody(new Response(null, { status: 401 }), 1024),
    "",
  );
  await assert.rejects(
    gatewayBody(
      new Response("<html>Bad proxy</html>", {
        headers: { "content-type": "text/html" },
      }),
      1024,
    ),
  );
  await assert.rejects(
    gatewayBody(new Response('{"broken"', { headers: json }), 1024),
  );
  await assert.rejects(
    gatewayBody(new Response(new Uint8Array([0xff]), { headers: json }), 1024),
  );
});

test("gateway bounds decompressed bytes even without an accurate Content-Length", async () => {
  const source = new TextEncoder().encode('{"label":"مرحبا"}');
  function chunks(header) {
    return new Response(
      new ReadableStream({
        start(controller) {
          controller.enqueue(source.slice(0, 11));
          controller.enqueue(source.slice(11));
          controller.close();
        },
      }),
      { headers: header ? { ...json, "content-length": header } : json },
    );
  }
  assert.equal(await gatewayBody(chunks(), source.length), '{"label":"مرحبا"}');
  await assert.rejects(gatewayBody(chunks(), source.length - 1));
  await assert.rejects(gatewayBody(chunks("1"), source.length - 1));
  await assert.rejects(gatewayBody(chunks("256"), source.length));
});

test("gateway accepts only current local session responses", () => {
  const valid = {
    token: "a".repeat(64),
    expiresAt: new Date(Date.now() + 60000).toISOString(),
  };
  assert.equal(sessionFromBody(JSON.stringify(valid)).token, valid.token);
  for (const value of [
    null,
    {},
    { ...valid, token: "invalid" },
    { ...valid, expiresAt: 1234 },
    { ...valid, expiresAt: "2020-01-01T00:00:00Z" },
  ]) {
    assert.throws(() => sessionFromBody(JSON.stringify(value)));
  }
});
