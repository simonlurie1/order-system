# Order system

Small simulation of an Amazon-style order: login, order, stock reservation, delivery, notification.
Full spec (Hebrew): `docs/SPEC.md`. Read it before writing code. If code and spec must differ, update the spec in the same change.

## Stack

- Backend: ASP.NET Core (current LTS), EF Core, PostgreSQL (one database per service)
- Messaging: Apache Kafka in KRaft mode
- Client: React + TypeScript
- Run: Docker Compose. Everything must start with `docker compose up --build`
- CI: GitHub Actions

## Rules

- Build one stage at a time, in the order of the spec. Do not start the next stage unasked.
- Five services: auth, orders, inventory, delivery, notifications. No service reads another service's database.
- Only auth-service holds the private key. Other services validate RS256 tokens with the public key (JWKS).
- Access token: 15 minutes, kept in browser memory. Refresh token: 7 days, HttpOnly cookie, stored hashed, rotated on every use, reuse revokes the family.
- Write to the database and to `outbox_messages` in one transaction. Never publish to Kafka directly from a request.
- Consumers are idempotent: insert into `processed_events` in the same transaction as the work. Commit the offset only afterwards.
- Failing messages go to `<topic>.dlq` after limited retries.
- Decrease stock with one conditional UPDATE. Stock never goes below zero.
- Every order query is filtered by the user id from the token.
- Async all the way: no `.Result` or `.Wait()`. Pass `CancellationToken`.
- Background workers create a DI scope per message. Never inject a DbContext into a singleton.
- Pass `correlationId` through HTTP, Kafka and logs.
- Secrets only in `.env` (ignored by git). Keep `.env.example` up to date.
- Prefer simple code over clever code. Add a library only when the reason can be stated in one sentence.

## Done for each stage

- Tests for the behavior added, and they pass
- `docker compose up --build` works
- README updated if the way to run changed
