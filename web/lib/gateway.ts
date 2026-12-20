const id =
  "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
const routes: [string, RegExp][] = [
  [
    "GET",
    new RegExp(
      "^identity/(me|profile|permissions|role-templates|sessions|actors|actor-names|users|roles|services)(/" +
        id +
        ")?$",
    ),
  ],
  [
    "POST",
    new RegExp(
      "^identity/(login|logout|password/(change|reset)|users|roles|services|users/" +
        id +
        "/(recovery|unlock)|services/" +
        id +
        "/rotate)$",
    ),
  ],
  ["PUT", new RegExp("^identity/(me|users/" + id + "|roles/" + id + ")$")],
  [
    "DELETE",
    new RegExp(
      "^identity/(users|roles|services|sessions)/" +
        id +
        "$|^identity/users/" +
        id +
        "/sessions$",
    ),
  ],
  ["GET", new RegExp("^assets(/" + id + ")?$")],
  [
    "GET",
    new RegExp(
      "^email/(settings|deliveries(/" + id + ")?|recipients/" + id + ")$",
    ),
  ],
  ["PUT", new RegExp("^email/recipients/" + id + "$")],
  ["POST", new RegExp("^email/(test|recovery/" + id + ")$")],
];
export function permitted(method: string, path: string) {
  return routes.some(([m, p]) => m === method && p.test(path));
}
export function safeOrigin(
  method: string,
  origin: string | null,
  expected: string,
) {
  return method === "GET" || (origin !== null && origin === expected);
}
