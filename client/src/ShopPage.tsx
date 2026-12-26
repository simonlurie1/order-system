import { useState } from "react";
import { useAuth } from "./AuthContext";
import { OrderList } from "./OrderList";
import { ProductRow } from "./ProductRow";
import { messageOf } from "./session";
import { useShop } from "./useShop";

export function ShopPage() {
  const { session } = useAuth();
  const { data, error, reload } = useShop(session);
  const [signOutError, setSignOutError] = useState<string | null>(null);

  const signOut = () => session.signOut().catch((failure: unknown) => setSignOutError(messageOf(failure)));

  return (
    <>
      <header>
        <h1>Order system</h1>
        <button className="secondary" onClick={signOut}>
          Sign out
        </button>
      </header>
      <main className="shop">
        {signOutError && (
          <p className="error" role="alert">
            You are still signed in. {signOutError}
          </p>
        )}
        {error && (
          <div className="error" role="alert">
            <p>{error}</p>
            <button className="secondary" onClick={reload}>
              Try again
            </button>
          </div>
        )}
        {!data && !error && <p>Loading…</p>}
        {data && (
          <>
            <section aria-labelledby="products-title">
              <h2 id="products-title">Products</h2>
              <ul className="rows">
                {data.products.map((product) => (
                  <ProductRow key={product.id} product={product} onOrdered={reload} />
                ))}
              </ul>
            </section>
            <section aria-labelledby="orders-title">
              <h2 id="orders-title">My orders</h2>
              <OrderList orders={data.orders} products={data.products} />
            </section>
          </>
        )}
      </main>
    </>
  );
}
