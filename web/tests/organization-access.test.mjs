import test from "node:test";
import assert from "node:assert/strict";
import { permitted, safeOrigin } from "../lib/gateway.ts";

const id = "22222222-2222-4222-8222-222222222222";
const access = {
  "platform/access": ["GET"],
  "platform/workspaces": ["GET"],
  "platform/organizations": ["POST"],
  [`platform/organizations/${id}/workspaces`]: ["POST"],
  [`platform/organizations/${id}`]: ["PUT"],
  "identity/workspaces": ["GET"],
  "identity/workspaces/link": ["POST"],
  "identity/workspaces/switch": ["POST"],
  [`identity/workspaces/${id}`]: ["DELETE"],
  "identity/invitations": ["GET", "POST"],
  "identity/invitations/options": ["GET"],
  [`identity/invitations/${id}/revoke`]: ["POST"],
  "identity/invitations/accept": ["POST"],
  "workspace/site-assets": ["GET"],
  "advisories/approved-channels": ["GET"],
  [`workspace/partner-sites/${id}`]: ["GET", "PUT", "DELETE"],
};
test("organization and workspace routes allow only declared methods and identifiers", () => {
  for (const [path, allowed] of Object.entries(access)) {
    for (const method of ["GET", "POST", "PUT", "DELETE", "PATCH"]) {
      assert.equal(
        permitted(method, path),
        allowed.includes(method),
        method + " " + path,
      );
      assert.equal(permitted(method, path + "/raw"), false);
      if (path.includes(id))
        assert.equal(permitted(method, path.replace(id, "invalid")), false);
      if (method !== "GET") {
        assert.equal(safeOrigin(method, null, "https://app.test"), false);
        assert.equal(
          safeOrigin(method, "https://elsewhere.test", "https://app.test"),
          false,
        );
      }
    }
  }
});
