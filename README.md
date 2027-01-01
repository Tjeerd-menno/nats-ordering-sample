# Ordering and fulfillment on NATS

A working sample that shows two projects together in a realistic system:

- [NATS Manager](https://github.com/Tjeerd-menno/nats-manager-ui) to inspect and administer the messaging
- [OpenIdentityStack](https://github.com/Tjeerd-menno/open-identity-stack) for sign-in and authorization everywhere

Customers order in a web shop, a warehouse packs and ships, and every step between them travels over NATS. One
account signs you in to both the shop and NATS Manager, and the same role assignments decide what you may do in each.

## Run it

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) with the .NET 10 runtime (NATS Manager targets .NET 10),
Node.js 24 or later, and Docker or Podman.

```powershell
git clone --recurse-submodules <this repository>
```

```powershell
dotnet run --project src/Shop.AppHost
```

`aspire run` works too. The first start pulls images and builds NATS Manager, so give it a few minutes. Nothing needs configuring:
passwords are generated once and kept in Aspire's local secret store, outside the repository.

| Open | For |
| --- | --- |
| http://localhost:7420 | The shop |
| http://localhost:7410 | NATS Manager. Choose the OpenID Connect sign-in |
| http://localhost:7401 | OpenIdentityStack console, as `admin@localhost.dev` |
| http://localhost:7490 | Aspire dashboard: logs, traces and the generated passwords. The start-up log prints a sign-in link |

### Demo users

All four share the `demo-user-password` parameter. To print it, with the
[Aspire CLI](https://aspire.dev/get-started/install-cli/):

```powershell
aspire secret get "Parameters:demo-user-password"
```

| User | In the shop | In NATS Manager |
| --- | --- | --- |
| `carla@shop.example` | Orders, sees only their own orders | Signs in, but has no access |
| `wes@shop.example` | Packs and ships | Read only |
| `maya@shop.example` | Everything, including restock and all orders | Operator |
| `pat@shop.example` | No access | Administrator |

### A short tour

1. Sign in to the shop as Carla and place an order. Leave the order page open.
2. In a private window sign in as Wes, pack the order and ship it. Carla's page updates by itself.
3. Order six mechanical keyboards; only five are in stock. The order is rejected and nothing stays reserved.
4. Sign in to NATS Manager as Pat and open **Shop (local)**. Find the order's events in the `ORDERS` and `FULFILLMENT`
   streams, the consumers, the `shop-stock` bucket, the packing slip in the object store and the `inventory` service.
5. In the identity console, remove a role from Wes. The shop APIs refuse the next request, even with the
   token Wes already had. Restarting the stack gives the role back.

The simulator places an order every 20 seconds so there is always traffic, and cancels its own orders that nobody packed within
five minutes, so stock does not run out. Stop it from the Aspire dashboard.

## How it fits together

```mermaid
flowchart LR
  Web[Shop web] --> Ordering[Ordering API] & Fulfillment[Fulfillment API]
  Simulator --> Ordering
  Ordering --> ODB[(ordering db)]
  Fulfillment --> FDB[(fulfillment db)]
  Ordering -- ORDERS stream --> Fulfillment
  Fulfillment -- FULFILLMENT stream --> Ordering
  Fulfillment -- request/reply --> Inventory[Inventory service]
  Inventory --> KV[(KV: stock, reservations)]
  Fulfillment --> Obj[(Object store: packing slips)]
  Manager[NATS Manager] -. observes and administers .-> NATS((NATS))
  Identity[OpenIdentityStack] -. signs in and authorizes .-> Web & Manager & Ordering & Fulfillment & Simulator
```

| NATS feature | Used for |
| --- | --- |
| JetStream streams and durable consumers | Order and warehouse events, at least once, de-duplicated by message id |
| Key-Value with compare-and-swap | Stock and reservations, so concurrent orders never oversell |
| Object store | Packing slips |
| Services (micro) | `inventory`, discoverable with health and statistics |
| Core publish/subscribe | Live order updates to browsers |

Ordering and fulfillment keep their state in PostgreSQL with EF Core 11 and publish through a transactional outbox, so an
event is never lost or sent for a change that was rolled back.

### Authentication and authorization

- **Shop web** is a public client using authorization code with PKCE. It reads permissions only to decide what to show.
- **The APIs** ask OpenIdentityStack to introspect the token on every request and check exact permissions such as
  `shop:fulfillment:process`. Withdrawing a role or ending a session therefore takes effect immediately.
- **The simulator** is a machine client with its own, smaller permission set.
- **NATS Manager** is a confidential client. It requests the `roles` scope, and `Oidc:RoleMappings` in the AppHost maps
  `nats-admin`, `nats-operator` and `nats-viewer` to its built-in roles.
- **NATS itself** has two accounts: one for the services, limited to the shop's subjects, and one for NATS Manager.

`Shop.Provisioner` registers all of this through OpenIdentityStack's Admin API at start-up. It is safe to run repeatedly and
writes the generated client secrets to `.local/identity.json`, which git ignores.

One step bypasses OpenIdentityStack: new password users stay unverified until they follow an emailed link, which needs a
mail server and HTTPS. For the four demo users only, the provisioner sets them active directly in the database. Do not
copy that into a real system. It also resets the demo users' roles and password at each start.

## Repository

| Path | What |
| --- | --- |
| `src/Shop.AppHost` | Aspire 17 app model for the whole stack |
| `src/Shop.Contracts` | Subjects, messages, permission names |
| `src/Shop.ServiceDefaults`, `src/Shop.Persistence` | Messaging, authentication, telemetry; EF Core and outbox |
| `src/Shop.Ordering.Api`, `src/Shop.Fulfillment.Api`, `src/Shop.Inventory.Service`, `src/Shop.Simulator` | Services |
| `src/Shop.Provisioner` | Identity and NATS Manager setup |
| `src/shop-web` | React frontend |
| `external/nats-manager-ui` | NATS Manager, pinned. The published 0.2.0 image predates its OpenID Connect support |
| `e2e` | Browser journeys against the running stack |
| `docs/contracts.md` | Ports, settings, HTTP routes and message flow |

## Tests

```powershell
dotnet test --solution Shop.slnx
```

```powershell
npm --prefix src/shop-web test
```

xUnit v3 on Microsoft Testing Platform v2 with NSubstitute and Shouldly. The integration tests start PostgreSQL and NATS
with Testcontainers, so the container runtime must be running.

`e2e` drives the running stack in a browser: ordering, packing and shipping, rejection, cancelling, roles and NATS Manager.
Start the AppHost first. It reads the demo password through the Aspire CLI, or from `DEMO_USER_PASSWORD`.

```powershell
npm --prefix e2e ci
```

```powershell
npm --prefix e2e exec playwright install chromium
```

```powershell
npm --prefix e2e test
```

GitHub Actions runs all of these on every pull request, including the browser suite against a freshly started stack.

## Updates

Dependabot checks every week for new versions of the packages, GitHub Actions, NATS Manager and the container images. The
image versions are in `src/Shop.AppHost/compose.images.yaml`, which the AppHost reads. Minor and patch updates of the images
merge by themselves once CI has passed; everything else waits for you.

## Start over

Stop the AppHost, delete the `.local` folder and remove the two volumes (with Podman, use `podman`):

```powershell
docker volume rm shop-postgres-data shop-nats-data
```

## Not for production

OpenIdentityStack runs in its Development mode over plain HTTP on localhost, with development signing keys and seeded
accounts. Everything binds to the local machine.

## License

[MIT](LICENSE)
