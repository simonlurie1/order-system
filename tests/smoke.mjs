// Checks the running system from the outside, through the website's address, like a browser does.
// Run from the repository root after "docker compose up --build -d":  node tests/smoke.mjs
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";

const SITE = "http://localhost:3000";
const KEYBOARD = "11111111-1111-1111-1111-111111111111"; // Has stock.
const MOUSE = "33333333-3333-3333-3333-333333333333"; // Has none.

const env = Object.fromEntries(
  readFileSync(".env", "utf8")
    .split(/\r?\n/)
    .filter((line) => line.includes("="))
    .map((line) => [line.slice(0, line.indexOf("=")), line.slice(line.indexOf("=") + 1)]),
);

async function call(method, path, { token, headers, body } = {}) {
  const response = await fetch(SITE + path, {
    method,
    headers: {
      "Content-Type": "application/json",
      ...(token && { Authorization: `Bearer ${token}` }),
      ...headers,
    },
    body: body && JSON.stringify(body),
  });
  const text = await response.text();
  const json = response.headers.get("content-type")?.includes("json") ? JSON.parse(text) : null;
  return { status: response.status, json, cookie: response.headers.get("set-cookie")?.split(";")[0] };
}

async function signIn(email, password) {
  const { status, json, cookie } = await call("POST", "/auth/login", { body: { email, password } });
  assert.equal(status, 200, `${email} can sign in`);
  return { token: json.accessToken, cookie };
}

const order = (token, productId, key = randomUUID()) =>
  call("POST", "/orders", {
    token,
    headers: { "Idempotency-Key": key },
    body: { items: [{ productId, quantity: 1 }] },
  });

async function waitForEnd(token, orderId) {
  for (let attempt = 0; attempt < 120; attempt++) {
    const { json } = await call("GET", `/orders/${orderId}`, { token });
    if (json.status === "Shipped" || json.status === "Rejected") return json.status;
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  throw new Error(`Order ${orderId} did not reach an end within a minute.`);
}

async function stockOf(token, productId) {
  const { json } = await call("GET", "/products", { token });
  return json.find((product) => product.id === productId).available;
}

async function check(name, work) {
  await work();
  console.log(`ok - ${name}`);
}

const alice = await signIn("alice@example.com", env.ALICE_PASSWORD);
const bob = await signIn("bob@example.com", env.BOB_PASSWORD);
let shippedOrder;

await check("an order with stock is shipped and takes the stock", async () => {
  const before = await stockOf(alice.token, KEYBOARD);
  const { status, json } = await order(alice.token, KEYBOARD);
  assert.equal(status, 202);
  assert.equal(await waitForEnd(alice.token, json.id), "Shipped");
  assert.equal(await stockOf(alice.token, KEYBOARD), before - 1);
  shippedOrder = json.id;
});

await check("an order without stock is rejected", async () => {
  const { json } = await order(alice.token, MOUSE);
  assert.equal(await waitForEnd(alice.token, json.id), "Rejected");
  assert.equal(await stockOf(alice.token, MOUSE), 0);
});

await check("the same request twice creates one order", async () => {
  const key = randomUUID();
  const [first, second] = [await order(alice.token, KEYBOARD, key), await order(alice.token, KEYBOARD, key)];
  assert.equal(first.json.id, second.json.id);
});

await check("a user cannot see the order of another user", async () => {
  assert.equal((await call("GET", `/orders/${shippedOrder}`, { token: bob.token })).status, 404);
});

await check("a missing or changed token is refused", async () => {
  const [header, payload, signature] = alice.token.split(".");
  const claims = JSON.parse(Buffer.from(payload, "base64url"));
  const changed = Buffer.from(JSON.stringify({ ...claims, role: "admin" })).toString("base64url");
  assert.equal((await call("GET", "/orders")).status, 401);
  assert.equal((await call("GET", "/orders", { token: `${header}.${changed}.${signature}` })).status, 401);
});

await check("a refresh token works once, and using it again ends the session", async () => {
  const renewed = await call("POST", "/auth/refresh", { headers: { Cookie: alice.cookie } });
  assert.equal(renewed.status, 200);
  assert.equal((await call("POST", "/auth/refresh", { headers: { Cookie: alice.cookie } })).status, 401);
  assert.equal((await call("POST", "/auth/refresh", { headers: { Cookie: renewed.cookie } })).status, 401);
});
