import type { Order, OrderStatus, Product } from "./api";

const STEPS: OrderStatus[] = ["Pending", "Reserved", "Shipped"];

const STATUS_TEXT: Record<OrderStatus, string> = {
  Pending: "Received, checking stock",
  Reserved: "Reserved, preparing delivery",
  Shipped: "Shipped",
  Rejected: "Cancelled, not enough stock",
};

const timeFormat = new Intl.DateTimeFormat("en-GB", { dateStyle: "medium", timeStyle: "short" });

export function OrderList({ orders, products }: { orders: Order[]; products: Product[] }) {
  if (orders.length === 0)
    return <p className="muted">No orders yet. Order a product and follow its progress here.</p>;

  const nameOf = (productId: string) =>
    products.find((product) => product.id === productId)?.name ?? "Unknown product";

  return (
    <ul className="rows orders">
      {orders.map((order) => (
        <li key={order.id}>
          <div>
            <h3>{order.items.map((item) => `${nameOf(item.productId)} × ${item.quantity}`).join(", ")}</h3>
            <p className="muted">
              <time dateTime={order.createdAt}>{timeFormat.format(new Date(order.createdAt))}</time>
            </p>
          </div>
          <Progress status={order.status} />
        </li>
      ))}
    </ul>
  );
}

/** Three steps that fill up. The text says the same, for people who do not see the colors. */
function Progress({ status }: { status: OrderStatus }) {
  const reached = STEPS.indexOf(status); // -1 when rejected.
  return (
    <div className="progress" data-status={status}>
      <p role="status">{STATUS_TEXT[status]}</p>
      <div className="steps" aria-hidden="true">
        {STEPS.map((step, index) => (
          <span key={step} className={index <= reached ? "done" : undefined} />
        ))}
      </div>
    </div>
  );
}
