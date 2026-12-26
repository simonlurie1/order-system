import { beforeEach, expect, test, vi } from "vitest";
import { FakeServer } from "./fakeServer";
import { Session, SignedOutError } from "./session";

let server: FakeServer;
let signedOut: ReturnType<typeof vi.fn<() => void>>;
let session: Session;

beforeEach(async () => {
  server = new FakeServer();
  signedOut = vi.fn<() => void>();
  session = new Session(signedOut);
  await session.signIn("alice@example.com", "right");
});

test("sends the access token and does not keep it in browser storage", async () => {
  await session.request("/products");
  expect(server.requests.at(-1)?.headers.get("Authorization")).toBe("Bearer token-1");
  expect(localStorage).toHaveLength(0);
  expect(sessionStorage).toHaveLength(0);
});

test("refreshes an expired token and sends the same request again", async () => {
  server.expireAccessToken();
  await session.request("/orders", { method: "POST", headers: { "Idempotency-Key": "k1" }, body: '{"items":[]}' });

  const attempts = server.requests.filter((request) => request.path === "/orders");
  expect(attempts.map((request) => request.headers.get("Authorization"))).toEqual(["Bearer token-1", "Bearer token-2"]);
  expect(attempts.map((request) => request.headers.get("Idempotency-Key"))).toEqual(["k1", "k1"]);
  expect(attempts[1]?.body).toBe('{"items":[]}');
});

test("requests that expire together share one refresh", async () => {
  server.expireAccessToken();
  await Promise.all([session.request("/products"), session.request("/orders"), session.request("/products")]);
  expect(server.count("POST", "/auth/refresh")).toBe(1);
});

test("signs the user out when the refresh is refused", async () => {
  server.expireAccessToken();
  server.signedIn = false;
  await expect(session.request("/products")).rejects.toBeInstanceOf(SignedOutError);
  expect(signedOut).toHaveBeenCalled();
});

test("tries again only once when the new token is refused too", async () => {
  server.expireAccessToken();
  vi.stubGlobal("fetch", wrapFetch(() => server.expireAccessToken()));
  await expect(session.request("/products")).rejects.toBeInstanceOf(SignedOutError);
  expect(server.count("GET", "/products")).toBe(2);
});

test("a network failure does not sign the user out", async () => {
  server.down = true;
  await expect(session.request("/products")).rejects.toThrow("Failed to fetch");
  expect(signedOut).not.toHaveBeenCalled();
});

/** Runs an action after every answer. */
function wrapFetch(afterAnswer: () => void): typeof fetch {
  const original = fetch;
  return async (input, init) => {
    const response = await original(input, init);
    afterAnswer();
    return response;
  };
}
