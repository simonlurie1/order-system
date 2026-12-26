import type { Session } from "./session";

export interface Product {
  id: string;
  name: string;
  available: number;
}

export type OrderStatus = "Pending" | "Reserved" | "Rejected" | "Shipped";

export interface Order {
  id: string;
  status: OrderStatus;
  createdAt: string;
  items: { productId: string; quantity: number }[];
}

export const getProducts = (session: Session) => session.request<Product[]>("/products");

export const getOrders = (session: Session) => session.request<Order[]>("/orders");

/** Sending the same key again returns the same order, so a repeated request is safe. */
export const createOrder = (session: Session, productId: string, quantity: number, idempotencyKey: string) =>
  session.request<Order>("/orders", {
    method: "POST",
    headers: { "Content-Type": "application/json", "Idempotency-Key": idempotencyKey },
    body: JSON.stringify({ items: [{ productId, quantity }] }),
  });
