import { vi } from "vitest";
import type { Order, Product } from "./api";

/** Takes the place of the services in tests. Like the real one, it accepts each refresh token once. */
export class FakeServer {
  signedIn = false;
  down = false;
  validToken = "";
  products: Product[] = [
    { id: "p1", name: "Desk lamp", available: 3 },
    { id: "p2", name: "Wireless mouse", available: 0 },
  ];
  orders: Order[] = [];
  requests: { method: string; path: string; headers: Headers; body: string }[] = [];
  /** Runs before an order request is answered, for example to throw a network error. */
  beforeOrderAnswer: () => void = () => {};

  private tokens = 0;
  private keys = new Map<string, Order>();

  constructor() {
    vi.stubGlobal("fetch", (path: string, init: RequestInit = {}) => this.handle(path, init));
    // jsdom has no locks. One tab at a time is enough here.
    Object.defineProperty(navigator, "locks", {
      configurable: true,
      value: { request: (_name: string, work: () => Promise<unknown>) => work() },
    });
  }

  expireAccessToken() {
    this.validToken = "expired";
  }

  count(method: string, path: string) {
    return this.requests.filter((request) => request.method === method && request.path === path).length;
  }

  private async handle(path: string, init: RequestInit): Promise<Response> {
    const method = init.method ?? "GET";
    const headers = new Headers(init.headers);
    this.requests.push({ method, path, headers, body: String(init.body ?? "") });
    await Promise.resolve();
    if (this.down) throw new TypeError("Failed to fetch");

    if (path === "/auth/login") {
      if (JSON.parse(String(init.body)).password !== "right") return new Response(null, { status: 401 });
      this.signedIn = true;
      return this.newToken();
    }
    if (path === "/auth/refresh") return this.signedIn ? this.newToken() : new Response(null, { status: 401 });
    if (path === "/auth/logout") {
      this.signedIn = false;
      return new Response(null, { status: 204 });
    }

    if (headers.get("Authorization") !== `Bearer ${this.validToken}`) return new Response(null, { status: 401 });
    if (path === "/products") return Response.json(this.products);
    if (method === "GET") return Response.json(this.orders);

    const key = headers.get("Idempotency-Key")!;
    let order = this.keys.get(key);
    if (!order) {
      order = {
        id: `order-${this.keys.size + 1}`,
        status: "Pending",
        createdAt: "2026-12-26T10:00:00Z",
        items: JSON.parse(String(init.body)).items,
      };
      this.keys.set(key, order);
      this.orders = [order, ...this.orders];
    }
    this.beforeOrderAnswer();
    return Response.json(order, { status: 202 });
  }

  private newToken() {
    this.validToken = `token-${++this.tokens}`;
    return Response.json({ accessToken: this.validToken, expiresIn: 900 });
  }
}
