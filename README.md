# Order system

A small simulation of an online order. A signed-in user orders a product, the stock is reserved, a delivery starts and the customer gets a message. Everything runs on one computer with Docker Compose.

Built with ASP.NET Core 10, EF Core, PostgreSQL, Apache Kafka, React and TypeScript.
The full specification, in Hebrew, is in [docs/SPEC.md](docs/SPEC.md).

## Architecture

```mermaid
flowchart TB
    WEB["Website, React<br/>אתר הלקוח"]

    AUTH["auth-service<br/>הזדהות וטוקנים"]
    ORD["orders-service<br/>הזמנות ומצב"]
    INV["inventory-service<br/>שריון מלאי"]
    DEL["delivery-service<br/>משלוח מדומה"]
    NOT["notifications-service<br/>הודעה ללקוח"]

    KAFKA[("Kafka<br/>אירועים בין השירותים")]

    WEB -- "login, refresh" --> AUTH
    WEB -- "orders + token" --> ORD
    WEB -- "products + token" --> INV
    ORD <-. "events" .-> KAFKA
    INV <-. "events" .-> KAFKA
    KAFKA <-. "events" .-> DEL
    KAFKA -. "events" .-> NOT

    classDef svc fill:#eeedfe,stroke:#534ab7,color:#26215c
    classDef data fill:#e1f5ee,stroke:#0f6e56,color:#04342c
    classDef client fill:#faece7,stroke:#993c1d,color:#4a1b0c
    class AUTH,ORD,INV,DEL,NOT svc
    class KAFKA data
    class WEB client
```

Solid arrows are HTTP requests, and dashed arrows are events. Each service has its own PostgreSQL database and user, and cannot connect to the database of another service. The orders and inventory services get the public key from the auth service, so they can check a token but cannot create one.

## The way of an order

```mermaid
sequenceDiagram
    participant W as Website
    participant O as Orders
    participant K as Kafka
    participant I as Inventory
    participant D as Delivery
    participant N as Notifications

    W->>O: POST /orders
    Note over O: Save the order and its event<br/>in one transaction
    O-->>W: 202 Accepted, Pending
    O->>K: order.placed
    K->>I: order.placed
    alt Enough stock
        I->>K: inventory.reserved
        K->>O: Reserved
        K->>D: inventory.reserved
        D->>K: delivery.started
        K->>O: Shipped
        K->>N: Message: on the way
    else Not enough stock
        I->>K: inventory.rejected
        K->>O: Rejected
        K->>N: Message: out of stock
    end
```

The website asks for the status every second until the order is shipped or rejected.

## Main decisions

| Problem | Solution | Code |
| --- | --- | --- |
| The order is saved, but the service stops before telling Kafka | Transactional outbox: the order and its event are saved together, and a background worker sends the event | [OutboxPublisher.cs](shared/BuildingBlocks/OutboxPublisher.cs) |
| Kafka may deliver an event twice | The event id is saved in the same transaction as the work, and a known id is skipped | [EventProcessor.cs](shared/BuildingBlocks/EventProcessor.cs) |
| One bad message blocks all those behind it | After three attempts it moves to a dead letter topic | [EventConsumer.cs](shared/BuildingBlocks/EventConsumer.cs) |
| Two orders for the last item | One conditional `UPDATE` checks and takes the stock | [ReserveStockHandler.cs](services/inventory-service/ReserveStockHandler.cs) |
| A double click or a lost answer | The client sends an idempotency key, unique for each user in the database | [OrderCreator.cs](services/orders-service/OrderCreator.cs) |
| Events of different topics arrive in another order | The status of an order only moves forward | [OrderStatusHandler.cs](services/orders-service/OrderStatusHandler.cs) |
| A stolen refresh token | It works once. A second use revokes every token from the same login | [RefreshTokenService.cs](services/auth-service/Tokens/RefreshTokenService.cs) |
| Several requests find an expired access token together | They share one refresh, also between tabs | [session.ts](client/src/session.ts) |
| Following one order through all the services | One correlation id passes through HTTP, Kafka and the logs | [CorrelationIdMiddleware.cs](shared/BuildingBlocks/CorrelationIdMiddleware.cs) |

The token is created and signed without a token library, to show each part of it: [AccessTokenIssuer.cs](services/auth-service/Tokens/AccessTokenIssuer.cs). Checking tokens uses the standard ASP.NET Core library.

## Known limits

- There is one Kafka server and one PostgreSQL server. A real system would run several copies.
- Payment is out of scope: an order is assumed to be paid.
- Delivery and mail are simulated.
- Nobody handles the dead letter topics automatically. A person has to look at them.
- Old rows in `outbox_messages` and `processed_events` are not deleted.
- The website runs over HTTP on `localhost`. Anywhere else it needs HTTPS, because the refresh cookie is secure.

## Run

You need Docker with Compose.

1. Create `.env` with random local secrets. On Windows run this in Git Bash:

```bash
sh infra/create-env.sh
```

2. Start everything:

```bash
docker compose up --build -d
```

3. Open http://localhost:3000. The demo users are described [below](#log-in).

`docker compose ps` shows the state of each part. Every service also answers `/health`, for example http://localhost:5002/health:

```json
{"status":"Healthy","checks":{"postgres":"Healthy","kafka":"Healthy"}}
```

The status is 503 when the database or Kafka is not available.

| Component | Address |
| --- | --- |
| Website | http://localhost:3000 |
| auth-service | http://localhost:5001 |
| orders-service | http://localhost:5002 |
| inventory-service | http://localhost:5003 |
| delivery-service | http://localhost:5004 |
| notifications-service | http://localhost:5005 |
| PostgreSQL | localhost:5432 |
| Kafka | localhost:9092 |

`docker compose down` stops everything and keeps the data. `docker compose down -v` also deletes the data.
The database passwords are set when the data is first created, so changing them in `.env` later requires `down -v`.

## Website

Open http://localhost:3000 in Chrome, Edge or Firefox and sign in as one of the demo users below. Use `localhost` and not `127.0.0.1`, because browsers accept the secure refresh cookie without HTTPS only there.

To see a rejection, open two tabs while a product has one item left, and order it in both.

nginx serves the website and passes `/auth`, `/products` and `/orders` to the services, so the browser works with one address. The access token is kept only in memory. When it expires, the client refreshes it once and sends the request again.

To work on the client with instant updates, start the services with Docker and then run:

```bash
cd client
npm ci
npm run dev
```

## Log in

There are two demo users, `alice@example.com` and `bob@example.com`. Their passwords are `ALICE_PASSWORD` and `BOB_PASSWORD` in `.env`.

| Request | What it does |
| --- | --- |
| `POST /auth/login` | Takes `email` and `password`. Returns an access token for 15 minutes and sets the refresh cookie |
| `POST /auth/refresh` | Replaces the refresh cookie and returns a new access token |
| `POST /auth/logout` | Revokes the refresh token and every token from the same login |
| `GET /.well-known/jwks.json` | The public key that other services use to check tokens |

## Orders

Every request needs the header `Authorization: Bearer <access token>`.

| Request | What it does |
| --- | --- |
| `POST /orders` | Creates an order. Also needs the header `Idempotency-Key` with a new UUID; repeating a request with the same key returns the same order |
| `GET /orders` | The latest 50 orders of the user |
| `GET /orders/{id}` | One order, only for its owner |

```json
{ "items": [{ "productId": "11111111-1111-1111-1111-111111111111", "quantity": 1 }] }
```

The order and its event are saved in one database transaction. A background worker then sends the event to Kafka, so an order is not lost when Kafka is down.

## Inventory

`GET /products` on the inventory service lists the products and how many are available. It needs the same `Authorization` header. The demo products have normal stock, one last item, and none.

The service reads `order.placed` and takes the stock of all the items or of none. It then publishes `inventory.reserved` or `inventory.rejected`. An event that arrives twice is handled once. A message that cannot be read, or that fails three times, moves to `order.placed.dlq`. While the database is down the service waits instead.

## Delivery and notifications

These two services work only with events, so `/health` is their only address. Delivery reads `inventory.reserved`, creates a simulated shipment and publishes `delivery.started`. Notifications writes a simulated mail to its log and its table for `delivery.started` and `inventory.rejected`:

```bash
docker compose logs notifications-service
```

The orders service listens to the same events and updates the status:

| From | To | When |
| --- | --- | --- |
| `Pending` | `Reserved` | `inventory.reserved` |
| `Pending` | `Rejected` | `inventory.rejected` |
| `Pending` or `Reserved` | `Shipped` | `delivery.started` |

## Test

You need the .NET SDK, version 10 or later, with the .NET 10 runtime. Docker must be running, because the service tests use temporary PostgreSQL and Kafka containers.

```bash
dotnet test
```

The client tests need Node.js 24 and no Docker:

```bash
cd client
npm ci
npm test
```

This one checks the whole running system from the outside. It creates a few orders:

```bash
node tests/smoke.mjs
```

GitHub Actions runs all three for every pull request and every push to `main`: [ci.yml](.github/workflows/ci.yml).

## Follow one order in the logs

Every answer has the header `X-Correlation-Id`. The same id is in the logs of every service that handled the order:

```bash
docker compose logs --no-log-prefix | grep <correlation id>
```

## Folders

| Folder | What is in it |
| --- | --- |
| `client/` | The website |
| `services/` | The five services |
| `shared/BuildingBlocks/` | Code that the services share: logs, token checks, outbox and consumer |
| `infra/` | Setup of `.env`, the databases and the Kafka topics |
| `tests/` | Tests of the services and of the whole system |
