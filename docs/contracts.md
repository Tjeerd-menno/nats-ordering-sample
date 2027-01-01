# Contracts

The code is authoritative for names and payloads: `src/Shop.Contracts` (subjects, buckets, messages, permissions).
This page fixes what code cannot express: ports, settings, HTTP routes and behaviour.

## Ports (loopback, fixed so OIDC redirect URIs are stable)

| Port | What |
| --- | --- |
| 7400 | OpenIdentityStack API and login. Issuer is exactly `http://localhost:7400/` |
| 7401 | OpenIdentityStack Management Web |
| 7410 | NATS Manager UI (Vite). Its backend is 7411 |
| 7420 | Shop web (Vite) |
| 7421 | Ordering API |
| 7422 | Fulfillment API |
| 7430 | NATS client port. Monitoring is 7431 |

## Settings (environment variables set by the AppHost)

| Setting | Used by |
| --- | --- |
| `Nats__Url`, `Nats__Username`, `Nats__Password` | every .NET service |
| `ConnectionStrings__ordering`, `ConnectionStrings__fulfillment` | the service that owns the database |
| `ConnectionStrings__openidentitystack` | `Shop.Provisioner identity`, only to activate the demo users |
| `Identity__Issuer` | APIs, simulator, provisioner |
| `Identity__SecretsFile` | APIs, simulator, provisioner. JSON, see `IdentitySecrets` |

## HTTP APIs

The browser calls same-origin paths on 7420. Vite proxies `/api/ordering/*` to 7421 and `/api/fulfillment/*`
to 7422 **without** rewriting, so the services map those full paths. All routes need `Authorization: Bearer`.
JSON is camelCase, enums are strings. Errors are RFC 9457 problem details; validation errors use the `errors` dictionary.

### Ordering (7421)

| Route | Permission | Behaviour |
| --- | --- | --- |
| `GET /api/ordering/catalog` | `shop:order:read` | `Product[]` |
| `GET /api/ordering/me` | any valid token | `{ "subject": string, "permissions": string[] }` for UI gating |
| `GET /api/ordering/orders` | `shop:order:read` | The latest 200 as `Order[]`, newest first. Own orders only, all orders with `shop:order:manage` |
| `GET /api/ordering/orders/{id}` | `shop:order:read` | `Order`. 404 when it belongs to someone else |
| `POST /api/ordering/orders` | `shop:order:create` | Body `{ "lines": [{ "sku", "quantity" }], "shipTo": ShippingAddress }`. Prices come from the catalog. 201 with `Order` |
| `POST /api/ordering/orders/{id}/cancel` | `shop:order:cancel` | 200 with `Order`. 409 once packed, shipped, rejected or cancelled. Same ownership rule |
| `GET /api/ordering/orders/live` | `shop:order:read` | `text/event-stream`. Each event is `data: <Order JSON>`. Same ownership rule. Sends a `: keep-alive` comment every 15 s and ends after 2 minutes, so clients must reconnect |

### Fulfillment (7422)

| Route | Permission | Behaviour |
| --- | --- | --- |
| `GET /api/fulfillment/tasks` | `shop:fulfillment:read` | `FulfillmentTask[]`, oldest open first, then closed |
| `POST /api/fulfillment/tasks/{orderId}/pack` | `shop:fulfillment:process` | `ReadyToPack` to `Packed`. 200 with the task, 404, or 409 |
| `POST /api/fulfillment/tasks/{orderId}/ship` | `shop:fulfillment:process` | Body `{ "carrier" }`. `Packed` to `Shipped`; generates the tracking number. 200, 400, 404 or 409 |
| `GET /api/fulfillment/tasks/{orderId}/packing-slip` | `shop:fulfillment:read` | `text/plain` from the object store. 404 until packed |
| `GET /api/fulfillment/stock` | `shop:inventory:read` | `StockItem[]` via the inventory NATS service |
| `POST /api/fulfillment/stock/{sku}/restock` | `shop:inventory:restock` | Body `{ "quantity": 1..1000 }`. 200 with `StockItem[]` |

## Message flow

1. Ordering commits the order (`Placed`) and an `OrderPlaced` outbox row in one EF Core transaction. The outbox
   publisher sends it to `ORDERS`.
2. Fulfillment (durable `fulfillment-orders`) requests `shop.inventory.reserve`. Success: it commits a `ReadyToPack`
   task with `FulfillmentAccepted`. Insufficient stock: a `Rejected` task with `FulfillmentRejected`.
3. A warehouse user packs (packing slip goes to the object store, `FulfillmentPacked`), then ships
   (`shop.inventory.commit` lowers on-hand stock, `FulfillmentShipped`).
4. Ordering (durable `ordering-progress`) moves the order along and appends history.
5. Cancelling is decided by ordering and emits `OrderCancelled`. Fulfillment releases the reservation and closes the
   task. If the task was packed in the meantime the cancellation still wins, until it is shipped.
6. After each commit ordering publishes the full `Order` on `shop.live.orders.{customerId}.{orderId}` (core NATS).

State: ordering and fulfillment each own a PostgreSQL database (`ConnectionStrings__ordering`,
`ConnectionStrings__fulfillment`) through EF Core 11 and apply their own migrations at startup. Inventory owns the KV
buckets `shop-stock` and `shop-reservations` and has no database.

Rules: every event leaves through the outbox (`Shop.Persistence`), never directly after `SaveChanges`. EF entities use
`xmin` as concurrency token; KV writes use the entry revision (compare-and-swap) and retry on conflict. Consumers ack
after the work is durable, skip what was already applied, NAK with a delay on transient faults and terminate
undeserializable messages. A late event never moves an order out of `Shipped`, `Rejected` or `Cancelled`.

## Identity

Issuer clients, roles and demo users are created by `Shop.Provisioner identity`.

| Client | Type | Scopes | Ceiling on `urn:sample:shop` |
| --- | --- | --- | --- |
| `shop-web` | SPA, public, code + PKCE | `openid profile email shop.api` | all `shop:*` keys, delegated |
| `nats-manager` | web, confidential, code + PKCE | `openid profile email roles` | none |
| `shop-simulator` | machine-to-machine | `shop.api` | `order:read`, `order:create`, `order:cancel` |
| `urn:sample:shop` | confidential, introspection only | `shop.api` | empty |

`shop-web` URIs: `http://localhost:7420/auth/callback`, `http://localhost:7420/auth/silent-callback`, post-logout
`http://localhost:7420/`. `nats-manager` URIs: `http://localhost:7410/signin-oidc`, post-logout
`http://localhost:7410/signout-callback-oidc`.

| Role | Permissions or effect |
| --- | --- |
| `shop-customer` | order read, create, cancel |
| `shop-warehouse` | fulfillment read, process; inventory read |
| `shop-manager` | every `shop:*` permission |
| `nats-admin`, `nats-operator`, `nats-viewer` | no shop permission; NATS Manager maps them to Administrator, Operator, ReadOnly |

| Demo user | Roles |
| --- | --- |
| `carla@shop.example` (Carla Customer) | `shop-customer` |
| `wes@shop.example` (Wes Warehouse) | `shop-warehouse`, `nats-viewer` |
| `maya@shop.example` (Maya Manager) | `shop-manager`, `nats-operator` |
| `pat@shop.example` (Pat Platform) | `nats-admin` |

All demo users share the `demo-user-password` AppHost parameter.
