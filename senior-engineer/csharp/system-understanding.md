# CatalogService System Understanding

## Simulated Layer

- **SimulatedCosmosContainer** — In-memory `ConcurrentDictionary` keyed by `Id`. Mimics Azure Cosmos DB. `CreateItemAsync` does a last-writer-wins upsert (silently overwrites if same Id). Methods named to resemble the real Cosmos SDK.
- **SimulatedBlobContainer** — Stores byte arrays keyed by blob name and returns a stable fake URL (`https://sim.blob.local/product-images/{blobName}`). Used by the bonus `AttachImageAsync` feature.
- **SimulatedQueue** — In-memory message queue (mimics Azure Storage Queue). The service publishes events here (e.g., "ImageAdded" after image upload). Tests can inspect `Messages` to verify events were fired.
- **ICosmosItem** — Marker interface requiring a string `Id` property, mirroring Cosmos DB's document id requirement.

## Models

- **Product** — Has `Id`, `Name`, `Category`, `Price`, `Stock`, and `ImageUrl` (nullable, ready for bonus feature). Implements `ICosmosItem`.
- **CreateProductRequest** — Record with `Name`, `Category`, `Price`, `Stock`.
- **UpdateProductRequest** — Record with `Name`, `Category`, `Price`, `Stock`.

## API Endpoints

| Endpoint | What it does | Notes |
|---|---|---|
| `GET /health` | Health check | Returns `{ status: "ok" }` |
| `GET /products?category=&page=&pageSize=` | List with optional category filter, ordered by Id, paginated | Defaults to page 1, size 10 |
| `GET /products/{id}` | Get by id | **BUG #4** — currently returns 200 with null body instead of 404 when not found |
| `POST /products` | Create | **BUG #2** — never generates an Id (stores with empty string Id). **BUG #3** — no validation (allows negative price, empty name) |
| `PUT /products/{id}` | Full replace update | Returns 404 if not found. Works correctly. |
| `DELETE /products/{id}` | Delete | Returns 204 on success, 404 if not found. Works correctly. |
| `POST /products/{id}/image` | **BONUS** — attach image to product | Not implemented yet. Expected flow: validate product exists -> upload blob -> persist `ImageUrl` on product -> publish "ImageAdded" event to queue |

## ServiceResult

Transport-agnostic response wrapper. A `record` with:
- `Status` (int) — maps to HTTP status codes
- `Value` (T?, optional) — the response payload
- `Error` (string?, optional) — error message

Static factory methods: `Ok`, `Created`, `NotFound`, `BadRequest`, `NoContent`.

`Program.cs` has a `ToHttp` helper that maps `ServiceResult.Status` to actual HTTP results (200->Ok, 201->Created, 204->NoContent, 400->BadRequest, 404->NotFound).

## Key Notes

- This is a **bug-fix exercise**. The service has 3 intentional bugs (BUG #2, #3, #4) plus the unimplemented bonus feature.
- The `Seed()` method pre-populates 12 demo products (ids `demo-1` through `demo-12`, category "demo") every time the service is constructed — pagination tests rely on this.
- The service layer stays clean of HTTP concerns; mapping happens at the edge in `Program.cs`.
