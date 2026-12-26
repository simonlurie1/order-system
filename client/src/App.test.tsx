import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, test } from "vitest";
import { App } from "./App";
import { FakeServer } from "./fakeServer";

let server: FakeServer;

beforeEach(() => {
  server = new FakeServer();
});
afterEach(cleanup);

async function signIn(password = "right") {
  await userEvent.type(await screen.findByLabelText("Email"), "alice@example.com");
  await userEvent.type(screen.getByLabelText("Password"), password);
  await userEvent.click(screen.getByRole("button", { name: "Sign in" }));
}

const orderLamp = async () => userEvent.click(await screen.findByRole("button", { name: "Order Desk lamp" }));

test("a wrong password shows an error and stays on the login page", async () => {
  render(<App />);
  await signIn("wrong");
  expect((await screen.findByRole("alert")).textContent).toBe("Wrong email or password.");
  expect(screen.getByRole("button", { name: "Sign in" })).toHaveProperty("disabled", false);
});

test("after sign in the products appear, and a product without stock cannot be ordered", async () => {
  render(<App />);
  await signIn();
  expect(await screen.findByText("3 in stock")).toBeTruthy();
  expect(screen.getByRole("button", { name: "Order Wireless mouse" })).toHaveProperty("disabled", true);
  expect(screen.getByText(/No orders yet/)).toBeTruthy();
});

test("a page reload keeps the user signed in with the refresh cookie", async () => {
  server.signedIn = true;
  render(<App />);
  expect(await screen.findByRole("heading", { name: "Products" })).toBeTruthy();
});

test("an order is followed until it is shipped, and then the page stops asking", async () => {
  server.signedIn = true;
  render(<App />);
  await orderLamp();
  expect(await screen.findByText("Received, checking stock")).toBeTruthy();

  server.orders = [{ ...server.orders[0]!, status: "Reserved" }];
  server.products = [{ ...server.products[0]!, available: 2 }];
  expect(await screen.findByText("Reserved, preparing delivery", {}, { timeout: 2000 })).toBeTruthy();
  expect(screen.getByText("2 in stock")).toBeTruthy();

  server.orders = [{ ...server.orders[0]!, status: "Shipped" }];
  expect(await screen.findByText("Shipped", {}, { timeout: 2000 })).toBeTruthy();

  const asked = server.count("GET", "/orders");
  await new Promise((resolve) => setTimeout(resolve, 1500));
  expect(server.count("GET", "/orders")).toBe(asked);
});

test("a failed refresh of the page is shown, and following continues when the server is back", async () => {
  server.signedIn = true;
  render(<App />);
  await orderLamp();
  await screen.findByText("Received, checking stock");

  server.down = true;
  expect(await screen.findByRole("alert", {}, { timeout: 2000 })).toBeTruthy();
  server.down = false;
  server.orders = [{ ...server.orders[0]!, status: "Rejected" }];
  expect(await screen.findByText("Cancelled, not enough stock", {}, { timeout: 2000 })).toBeTruthy();
  expect(screen.queryByRole("alert")).toBeNull();
});

test("trying again after a lost answer does not create a second order", async () => {
  server.signedIn = true;
  server.beforeOrderAnswer = () => {
    server.beforeOrderAnswer = () => {};
    throw new TypeError("Failed to fetch");
  };
  render(<App />);
  await orderLamp();
  expect((await screen.findByRole("alert")).textContent).toContain("Cannot reach the server");
  await orderLamp();
  await screen.findByText("Received, checking stock");
  expect(server.count("POST", "/orders")).toBe(2);
  expect(server.orders).toHaveLength(1);
});

test("two orders one after the other are two orders", async () => {
  server.signedIn = true;
  render(<App />);
  await orderLamp();
  await screen.findByText("Received, checking stock");
  await orderLamp();
  await waitFor(() => expect(server.orders).toHaveLength(2));
});

test("sign out returns to the login page", async () => {
  server.signedIn = true;
  render(<App />);
  await userEvent.click(await screen.findByRole("button", { name: "Sign out" }));
  expect(await screen.findByRole("button", { name: "Sign in" })).toBeTruthy();
  expect(server.signedIn).toBe(false);
});

test("a server that cannot be reached at the start offers to try again", async () => {
  server.signedIn = true;
  server.down = true;
  render(<App />);
  const retry = await screen.findByRole("button", { name: "Try again" });
  server.down = false;
  await userEvent.click(retry);
  expect(await screen.findByRole("heading", { name: "Products" })).toBeTruthy();
});
