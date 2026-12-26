import { useRef, useState, type FormEvent } from "react";
import { createOrder, type Product } from "./api";
import { useAuth } from "./AuthContext";
import { messageOf } from "./session";

const MAX_QUANTITY = 100; // The limit of the orders service.

export function ProductRow({ product, onOrdered }: { product: Product; onOrdered: () => Promise<void> }) {
  const { session } = useAuth();
  const [quantity, setQuantity] = useState("1");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // One key for one order. After a failure the key stays, because the order may have been saved
  // even though the answer was lost. Trying again with the same key cannot create a second order.
  const idempotencyKey = useRef<string | null>(null);

  const soldOut = product.available === 0;

  function changeQuantity(value: string) {
    setQuantity(value);
    idempotencyKey.current = null; // Another quantity is another order.
  }

  async function order(event: FormEvent) {
    event.preventDefault();
    idempotencyKey.current ??= crypto.randomUUID();
    setBusy(true);
    setError(null);
    try {
      await createOrder(session, product.id, Number(quantity), idempotencyKey.current);
      idempotencyKey.current = null;
      setQuantity("1");
      await onOrdered();
    } catch (failure) {
      setError(messageOf(failure));
    } finally {
      setBusy(false);
    }
  }

  return (
    <li>
      <div>
        <h3>{product.name}</h3>
        <p className={soldOut ? "muted" : undefined}>{soldOut ? "Out of stock" : `${product.available} in stock`}</p>
      </div>
      <form onSubmit={order}>
        <input
          type="number"
          aria-label={`Quantity of ${product.name}`}
          min={1}
          max={Math.min(product.available, MAX_QUANTITY)}
          required
          value={quantity}
          onChange={(event) => changeQuantity(event.target.value)}
          disabled={soldOut || busy}
        />
        <button aria-label={`Order ${product.name}`} disabled={soldOut || busy}>
          {busy ? "Ordering…" : "Order"}
        </button>
      </form>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </li>
  );
}
