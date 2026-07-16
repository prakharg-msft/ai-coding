# Catalog Service — Session Summary

## Overview

Spring Boot exercise simulating an Azure-backed product catalog service. All "cloud"
dependencies (Cosmos DB, Blob Storage, Queue) are in-memory stand-ins so the app runs
with zero external dependencies.

```
HTTP request
     │
     ▼
ProductController (web layer)
     │  delegates every route to ProductService, maps ServiceResult → ResponseEntity
     ▼
ProductService (business logic)
     │
     ├─► SimulatedCosmosContainer<Product>  (products)   — in-memory ConcurrentHashMap keyed by id
     ├─► SimulatedBlobContainer             (images)     — in-memory map, returns a fake blob URL
     └─► SimulatedQueue                     (events)     — in-memory list acting as an event log
```

### Components

- **`CatalogServiceApplication`** — Spring Boot entry point; wires up the three simulated
  infra beans (`SimulatedCosmosContainer<Product>`, `SimulatedBlobContainer`, `SimulatedQueue`).
- **`web/ProductController`** — thin REST layer: `GET /health`, `GET /products`,
  `GET /products/{id}`, `POST /products`, `PUT /products/{id}`, `DELETE /products/{id}`,
  `POST /products/{id}/image`. Delegates to `ProductService` and translates `ServiceResult`
  status codes (200/201/204/400/404) into `ResponseEntity`.
- **`service/ProductService`** — all business logic; seeds 12 demo products on construction.
- **`service/ServiceResult<T>`** — framework-agnostic result wrapper (status/value/error).
- **`model/Product`** (implements `CosmosItem`), `CreateProductRequest`, `UpdateProductRequest`.
- **`simulated/`** — `SimulatedCosmosContainer<T>` (generic CRUD + predicate query),
  `SimulatedBlobContainer` (byte[] → fake URL), `SimulatedQueue` (append-only message list).

## Bugs fixed this session

1. **Pagination ignored** (`ProductService.list`) — now slices the sorted, filtered list
   using `(page-1)*pageSize` as the offset, clamped to list bounds.
2. **Missing product returned 200 with null body** (`ProductService.get`) — now returns
   404 via `ServiceResult.notFound(...)` when the item isn't found.
3. **No price validation on create** (`ProductService.create`) — now returns 400 when
   `price <= 0`.
4. **Product id never generated on create** (`ProductService.create`) — now assigns
   `UUID.randomUUID().toString()` before persisting.
5. **`attachImage` was unimplemented** — now: validates the product exists (404 otherwise),
   uploads bytes to `SimulatedBlobContainer`, persists the resulting URL on `imageUrl`,
   publishes an `"ImageAdded:<id>:<url>"` event to `SimulatedQueue`, returns 200 with the
   updated product.

## Tests added (`ProductApiTests`)

Beyond the existing happy-path/404 tests for image upload, added corner cases that
autowire `SimulatedBlobContainer` / `SimulatedQueue` directly to assert side effects:

- Upload stores exactly one blob in the blob container.
- Upload publishes exactly one `"ImageAdded"` event containing the product id.
- Upload to a missing product returns 404 **and** leaves blob/queue untouched (validation
  happens before any writes).
- Uploading twice to the same product produces two distinct URLs, two blobs, two events,
  and `GET` reflects the latest URL.
- Missing `Content-Type` header still succeeds (falls back to the controller's default).
- Empty request body (`byte[0]`) — discovered that Spring rejects an empty `@RequestBody
  byte[]` with 400 *before* it reaches `ProductService` at all. Correct REST behavior, so
  the test asserts 400 + zero side effects rather than treating it as a defect.

## Final result

```
Tests run: 17, Failures: 0, Errors: 0, Skipped: 0
BUILD SUCCESS
```

## How to run tests

```
cd ai-coding/senior-engineer/java
mvn test
```
