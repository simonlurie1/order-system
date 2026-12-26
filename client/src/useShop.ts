import { useCallback, useEffect, useRef, useState } from "react";
import { getOrders, getProducts, type Order, type Product } from "./api";
import { messageOf, SignedOutError, type Session } from "./session";

const POLL_INTERVAL = 1000;

const isOpen = (order: Order) => order.status === "Pending" || order.status === "Reserved";

/** The products and the user's orders. While an order is on its way, asks the server again every second. */
export function useShop(session: Session) {
  const [data, setData] = useState<{ products: Product[]; orders: Order[] } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [finishedLoads, setFinishedLoads] = useState(0);
  const latestLoad = useRef(0);

  const reload = useCallback(async () => {
    const thisLoad = ++latestLoad.current;
    try {
      const [products, orders] = await Promise.all([getProducts(session), getOrders(session)]);
      if (thisLoad !== latestLoad.current) return; // A newer answer is on its way. Do not show an old one after it.
      setData({ products, orders });
      setError(null);
    } catch (failure) {
      if (thisLoad !== latestLoad.current || failure instanceof SignedOutError) return;
      setError(messageOf(failure));
    }
    setFinishedLoads((count) => count + 1);
  }, [session]);

  useEffect(() => {
    void reload();
  }, [reload]);

  // Each finished load starts the timer for the next one, so requests never pile up when the server is slow.
  const waiting = data?.orders.some(isOpen) ?? false;
  useEffect(() => {
    if (!waiting) return;
    const timer = setTimeout(reload, POLL_INTERVAL);
    return () => clearTimeout(timer);
  }, [waiting, finishedLoads, reload]);

  return { data, error, reload };
}
