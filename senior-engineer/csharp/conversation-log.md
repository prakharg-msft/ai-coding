# Conversation Log — C# CatalogService Bug Fixes & Image Upload

## Session Summary

This session covered:
1. Understanding the C# CatalogService project structure
2. Setting up and running the test suite (.NET 10.0)
3. Identifying and fixing 4 bugs in ProductService.cs
4. Adding page/pageSize validation with tests
5. Designing and implementing the bonus AttachImageAsync feature
6. Cost analysis for production-scale image upload

---

## Phase 1: Project Setup

- Confirmed .NET 10.0.302 SDK is installed
- Built the solution successfully
- Ran tests: 11 total, 2 passing, 9 failing

### Failing Tests Identified:
- **Pagination:** `List_Respects_PageSize`, `List_Returns_Remainder_On_Last_Page`
- **Validation:** `Create_Rejects_Negative_Price`, `Create_Rejects_NonPositive_Price`
- **404 semantics:** `Get_Missing_Returns_404`, `Delete_Then_Get_Returns_404`
- **Resource creation:** `Create_Assigns_NonEmpty_Id_And_Is_Retrievable`
- **Bonus (image upload):** 2 tests with NotImplementedException

---

## Phase 2: Bug Analysis

### Bug #1 — Pagination in ListAsync
**Problem:** `IReadOnlyList<Product> items = ordered;` — pagination parameters ignored.
**Fix:** Applied `.Skip((page - 1) * pageSize).Take(pageSize).ToList()`

### Bug #2 — ID generation in CreateAsync
**Problem:** `Id` never assigned, defaults to `string.Empty`. Product stored under key "" and can't be fetched.
**Discussion:** No existing GUID pattern in codebase. Team confirmed using `Guid.NewGuid().ToString()`.
**Fix:** `Id = Guid.NewGuid().ToString()`

### Bug #3 — No input validation in CreateAsync
**Problem:** Zero/negative price accepted without validation.
**Fix:** `if (request.Price <= 0) return ServiceResult<Product>.BadRequest("Price must be positive");`

### Bug #4 — Missing product returns 200 instead of 404
**Problem:** `GetAsync` returns `Ok(product!)` even when product is null.
**Fix:** Added null check returning `NotFound` before the `Ok` return.

### Additional: Page/PageSize Validation
**Discussion:** User pointed out that `page` could be 0 or negative from query string. No test covers it, but it's a valid concern.
**Decision:** Added validation in `ListAsync` rejecting `page <= 0` or `pageSize <= 0` with 400.
**Tests added:** 4 new tests for zero/negative page and pageSize.

### Results after bug fixes:
- 15 total tests, 13 passing, 2 failing (only bonus NotImplementedException)

---

## Phase 3: AttachImageAsync Design

### Requirements (from README + code comments + tests):
1. POST /products/{id}/image receives raw image bytes
2. Product not found -> 404
3. Upload bytes to SimulatedBlobContainer
4. Persist blob URL on product.ImageUrl
5. Publish "ImageAdded" event to SimulatedQueue
6. Return updated product with 200 OK

### Assumptions (confirmed with team):
1. Blob naming: test doesn't prescribe scheme, using "{id}" as blob name
2. Event format: `{"event":"ImageAdded","productId":"..."}`
3. contentType parameter accepted but not stored (tests don't assert it)

### Architecture:
```
ReadProduct(id) -> null? return 404
UploadBlob(id, content) -> returns URL
product.ImageUrl = url
ReplaceProduct(product) -> persists
SendEvent(json) -> publishes
return Ok(product)
```

---

## Phase 4: Production Cost Analysis

### Cost-increasing scenarios at 100K scale (ranked most to least expensive):

| Rank | Scenario | Reason |
|------|----------|--------|
| 1 | No payload size limit | Unbounded per-request cost (memory + storage + egress) |
| 2 | Duplicate downstream events | Multiplicative fan-out to expensive consumers |
| 3 | Repeated uploads, no dedup | Hits all 3 billable services per duplicate |
| 4 | 404 floods (non-existent products) | Burns Cosmos RUs at volume |
| 5 | Blob overwrite amplification | Cheap per-transaction, no storage growth |
| 6 | No existence caching | 1 extra RU per request, marginal |

### Design Options Discussed:
- **Option A:** Simple sequential (current) — no concurrency protection, no rollback
- **Option B:** Unique blob name + optimistic concurrency (ETag)
- **Option C:** Upload-then-confirm (saga-lite) with compensation

**Decision:** Implement Option A (passes tests, matches simulator capabilities), structured for easy upgrade to Option B.

---

## Phase 5: Implementation

### Final AttachImageAsync code:
```csharp
public async Task<ServiceResult<Product>> AttachImageAsync(string id, byte[] content, string contentType)
{
    var product = await _products.ReadItemAsync(id);
    if (product is null)
        return ServiceResult<Product>.NotFound($"Product '{id}' not found");

    var blobName = id;
    var url = await _images.UploadAsync(blobName, content);

    product.ImageUrl = url;
    await _products.ReplaceItemAsync(product);

    await _events.SendMessageAsync($"{{\"event\":\"ImageAdded\",\"productId\":\"{id}\"}}");

    return ServiceResult<Product>.Ok(product);
}
```

### Final test results: 15 total, 15 passed, 0 failed

---

## Files Modified:
- `csharp/src/CatalogService/Services/ProductService.cs` — All bug fixes + AttachImageAsync
- `csharp/tests/CatalogService.Tests/ProductApiTests.cs` — 4 new pagination validation tests
- `.kiro/designs/attach-image-design.md` — Design document

---

## Phase 6: Git Setup (in progress)
- Initialized git repo
- Added remote: https://github.com/prakharg-msft/ai-coding.git
- Branch creation and push pending
