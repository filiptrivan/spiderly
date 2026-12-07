---
name: backend-hooks
description: Override Spiderly lifecycle hooks to customize generated CRUD behavior. Use when overriding lifecycle hooks, customizing generated CRUD logic, adding business logic to save/delete/get operations, handling MARS exceptions or transaction issues, or throwing business/security-violation exceptions.
---

# Backend Hooks

## Inheritance Chain

```
ServiceBase (Spiderly.Shared — concrete base class)
        ↓
{Entity}ServiceGenerated (generated — per-entity virtual hooks)
        ↓
{Entity}Service (your code — override hooks here)
```

Each entity gets its own generated service class. All generated methods are `public virtual` or `protected virtual`. Override them by creating an `{Entity}Service` class that inherits from `{Entity}ServiceGenerated`. DI registration is fully auto-generated — the source generator detects your override class and registers it automatically.

The generated service receives `EntityServiceDependencies` (bundles `IApplicationDbContext`, `ExcelService`, `AuthorizationService`, `IFileManager`, `IStringLocalizer`, `IServiceProvider`). Access them via `_deps`.

## Hook Signatures by Phase

### Save Flow (execution order)

A save runs in three steps: **Normalize**, **Validate**, **Write**. Authorization runs first.

```
0. Authorization (insert or update, unless [DoNotAuthorize])
-- Normalize (in memory) --
1. Normalize{Entity}(SaveBodyDTO), then each ordered child's Normalize (its OrderNumber and parent key stamped first)
-- Validate (reads only) --
2. Generated validators: SaveBodyDTOValidationRules, {Entity}DTOValidationRules (NotEmpty, Length, etc.), each complex M2M row's, each ordered child's
3. Validate{Entity}Async(SaveBodyDTO), then each ordered child's — only when step 2 passed
   (any refusal so far → 422 validation_failed, each error under its JSON Pointer; nothing below runs)
-- Write (one transaction) --
4. OnBeforeSave{Entity}AndReturnMainUIFormDTO(SaveBodyDTO)
5. OnBefore{Entity}IsMapped(DTO)
6. OnBefore{Entity}Insert(entity, DTO)  — or —  OnBefore{Entity}Update(entity, DTO)
7. SaveChangesAsync
8. Update M2M + ordered O2M collections
9. OnAfterSave{Entity}AndReturnMainUIFormDTO(SaveBodyDTO, MainUIFormDTO)
```

**A dry run** (`PUT .../Save{Entity}?dryRun=true`, or `DryRunSave{Entity}Async` on the service) runs steps 0–3 and stops: no transaction, no write hook, nothing stored. A body that passes answers **204** with no body (the form a save returns is built from the saved rows); a refusal answers the same 422 the save would.

Where each kind of code goes:

- **Normalize{Entity}** — change the body in memory: trim, upper-case, fill a server-owned field (a hash, a computed value, the acting principal). It runs before the generated validators, so a `[UIDoNotGenerate]` + `[Required]` field the server fills goes here. It must not read or write the database or the network.
- **Validate{Entity}Async** — refuse the body. It may read the database and the network, and it never writes. Return a `FieldErrors`, each message under a JSON Pointer into the SaveBodyDTO (`JsonPointer.Child(...)`), e.g. `/productDTO/sku` or `/orderedVariantsSaveBodyDTO/2/variantDTO/sku`.
- **OnBefore… / OnAfter…** — writes only (side effects, related rows). A refusal thrown here never shows in a dry run.

**A unique violation** at step 7 or 8 (a holder committed after step 3, or an index no Validate rule covers) rolls the save back and never retries it. Spiderly runs steps 1–3 again in a new scope (`UniqueViolation.WriteAsync`): when they refuse, the client gets their 422, the same as a plain clash. When they pass, it maps the violated index through the EF model and answers 422 with `UniqueValueTaken` under each field of the index, with no query; an ordered child's pointer names its index. Put `[DerivedFrom(nameof(Source))]` on a column the write or the database fills from another property, so the error points at the field the body holds. An index the model does not hold answers a generic 422 under the empty pointer. A foreign-key violation keeps its 409.

A server-owned field that needs a database read to fill (e.g. keep the stored hash on update) is not a DTO field to validate: mark it `[ReadOnly]` or set it on the entity in `OnBefore{Entity}Update`.

This same pipeline also runs **per child** when children are saved inline through a parent's `[UIOrderedOneToMany]` list. The parent normalizes and validates every child with itself (a child's errors sit under `/ordered{Children}SaveBodyDTO/{index}/...`), and its step 8 writes each kept child through the child's own `Write{Child}AndReturnMainUIFormDTO`, so a child entity's write hooks (steps 4 and 9) fire regardless of which page saved it. The parent's save carries the authorization decision.

On the **update path**, the entity load before step 6b goes through `GetInstanceAsync(id, dto.Version)` — it throws a localized `ConcurrencyException` (HTTP 409) when the client's `Version` is stale, and the whole flow runs in a transaction. Generated saves are therefore protected by optimistic concurrency out of the box; don't add manual race-condition guards to hooks for plain concurrent edits. Mechanism and limits: `entity-design` skill, *Base Classes* (`BusinessObject` `Version`).

**Signatures:**

```csharp
// Step 1 — change the body in memory, before every validator
protected virtual void Normalize{Entity}({Entity}SaveBodyDTO saveBodyDTO) { }

// Step 3 — refuse the body; may read, never writes
protected virtual Task<FieldErrors> Validate{Entity}Async(
    {Entity}SaveBodyDTO saveBodyDTO) => Task.FromResult(new FieldErrors());

// Step 4 — first write hook, inside the transaction
protected virtual async Task OnBeforeSave{Entity}AndReturnMainUIFormDTO(
    {Entity}SaveBodyDTO saveBodyDTO) { }

// Step 5 — just before DTO→Entity mapping
protected virtual async Task OnBefore{Entity}IsMapped(
    {Entity}DTO dto) { }

// Step 6a — after mapping, before insert
protected virtual async Task OnBefore{Entity}Insert(
    {Entity} entity, {Entity}DTO dto) { }

// Step 6b — after loading from DB, before update
protected virtual async Task OnBefore{Entity}Update(
    {Entity} entity, {Entity}DTO dto) { }

// Step 9 — after everything is saved
protected virtual async Task OnAfterSave{Entity}AndReturnMainUIFormDTO(
    {Entity}SaveBodyDTO saveBodyDTO,
    {Entity}MainUIFormDTO mainUIFormDTO) { }
```

### Delete Hooks

```csharp
// Before the delete — rows still exist; validation / capturing data that dies with the rows.
// Default forwards to OnBefore{Entity}ListDelete with a single-element list.
public virtual Task OnBefore{Entity}Delete({IdType} id) =>
    OnBefore{Entity}ListDelete(id.StructToList());

public virtual async Task OnBefore{Entity}ListDelete(List<{IdType}> ids) { }

// After the delete (cascades included), still inside the transaction — queries observe
// the post-delete state; writes commit or roll back atomically with the delete.
// Default forwards to OnAfter{Entity}ListDelete with a single-element list.
public virtual Task OnAfter{Entity}Delete({IdType} id) =>
    OnAfter{Entity}ListDelete(id.StructToList());

public virtual async Task OnAfter{Entity}ListDelete(List<{IdType}> deletedIds) { }
```

**When single and batch deletes need the same logic, override only the list hook** — the single-id path forwards to it automatically. Override the single hook only when the per-id behaviour genuinely diverges from the batch case.

**Recomputing denormalized aggregates belongs in the After hook**, where a plain query reads the real post-delete state. In the Before hook the doomed rows still exist, so an aggregate query there would have to exclude them by hand to simulate the future state.

### Get Hooks

```csharp
// After MainUIFormDTO is constructed (enrich with computed fields)
protected virtual async Task OnAfterGet{Entity}MainUIFormDTO(
    {Entity}MainUIFormDTO mainUIFormDTO) { }
```

### Paginated List (override the whole method)

Override in your `{Entity}Service`:

```csharp
public override async Task<PaginatedResultDTO<{Entity}DTO>> GetPaginated{Entity}List(
    FilterDTO filterDTO, IQueryable<{Entity}> query, bool authorize)
{
    query = query.Where(x => x.IsActive);
    return await base.GetPaginated{Entity}List(filterDTO, query, authorize);
}
```

### Blob/File Upload Hooks

```csharp
// Before upload authorization
public virtual async Task OnBefore{Property}BlobFor{Entity}UploadIsAuthorized(
    IFormFile file, {IdType} id) { }

// Before upload to storage (transform bytes, validate)
public virtual async Task<byte[]> OnBefore{Property}BlobFor{Entity}IsUploaded(
    Stream stream, IFormFile file, {IdType} id) { }

// Image-specific hooks (called by OnBefore*IsUploaded for raster image content
// types only — ImageProcessing.IsOptimizableImage; SVG/video/PDF pass through raw)
public virtual async Task ValidateImageFor{Property}Of{Entity}(
    Stream stream, IFormFile file, {IdType} id) { }
public virtual async Task<byte[]> OptimizeImageFor{Property}Of{Entity}(
    Stream stream, IFormFile file, {IdType} id) { }
```

### Relationship Hooks

```csharp
// Customize the base query for M2M autocomplete/dropdown
protected virtual async Task<IQueryable<{Related}>> GetAll{Property}QueryFor{Entity}(
    IQueryable<{Related}> query) { return query; }
```

## All Hooks Run Inside Transactions

Every generated method wraps its logic in `_context.WithTransactionAsync(...)`. Nested calls reuse the existing transaction. You do **not** need to start your own transaction in hooks.

**Generated CRUD operations flush the change tracker before commit**, so you can stage tracked writes — an entity `Add`/`Update`, or `IOutbox.Enqueue` — inside any `OnBefore...` hook or the delete-side `OnAfter...Delete` hooks, and they persist atomically with the operation; no manual `SaveChangesAsync`. This holds even though the delete path deletes via untracked bulk `ExecuteDeleteAsync` — the operation still flushes whatever the hook staged. Two exceptions: the save-side `OnAfterSave...` hook runs after the save's own flush, so a tracked write staged there needs its own `SaveChangesAsync`; and in a **custom** (non-hook) `WithTransactionAsync` block you must `SaveChangesAsync` yourself — `WithTransactionAsync`'s clean-tracker-at-commit guard throws otherwise.

If you need a transaction in **custom** (non-hook) methods:

```csharp
await _context.WithTransactionAsync(async () =>
{
    // all DB operations here are transactional
});
```

## Exception Types

| Type | HTTP Status | When to Use |
|---|---|---|
| `FieldErrors` returned from `Validate{Entity}Async` | 422 | A refusal of a field of a save: shown at its field, and in a dry run |
| `BusinessException(message)` | 400 | A refusal that is not about one field of a save body |
| `SecurityViolationException()` | 403 | Impossible conditions, tampering, unauthorized access |

```csharp
throw new BusinessException("Sale price must be less than regular price.");
throw new SecurityViolationException(); // logs detailed message server-side, returns generic error
```

Both surface in the admin UI automatically — the global HTTP-error interceptor toasts the `BusinessException` message (and a safe generic message for everything else). Throw and return; don't build a parallel error channel or per-call frontend handling.

## PostgreSQL MARS Pitfall

EF Core on PostgreSQL does **not** support Multiple Active Result Sets. You'll get a `NpgsqlOperationInProgressException` if you enumerate two queries concurrently.

**Fix 1 — Materialize with `.Select()` before starting another query:**

```csharp
// BAD — lazy enumeration holds the connection open
var dict = await _context.DbSet<Product>().ToDictionaryAsync(x => x.Id, x => x.Name);

// GOOD — materialize first
var dict = await _context.DbSet<Product>()
    .Select(x => new { x.Id, x.Name })
    .ToDictionaryAsync(x => x.Id, x => x.Name);
```

**Fix 2 — Use `.Include()` instead of lazy loading navigation properties:**

```csharp
// BAD — accessing Product.Category triggers lazy load while connection is busy
var products = await _context.DbSet<Product>().ToListAsync();
var names = products.Select(p => p.Category.Name); // MARS error

// GOOD — eager load
var products = await _context.DbSet<Product>()
    .Include(p => p.Category)
    .ToListAsync();
```

## Real-World Example

```csharp
public class ProductService : ProductServiceGenerated
{
    private readonly MeilisearchService _meilisearchService;
    private readonly StorefrontRevalidationService _storefrontRevalidationService;

    public ProductService(
        EntityServiceDependencies deps,
        MeilisearchService meilisearchService,
        StorefrontRevalidationService storefrontRevalidationService
    ) : base(deps)
    {
        _meilisearchService = meilisearchService;
        _storefrontRevalidationService = storefrontRevalidationService;
    }

    protected override async Task OnBeforeSaveProductAndReturnMainUIFormDTO(
        ProductSaveBodyDTO saveBodyDTO)
    {
        // Validate variant prices
        foreach (ProductVariantSaveBodyDTO v in saveBodyDTO.OrderedProductVariantsSaveBodyDTO)
        {
            if (v.ProductVariantDTO.SalePrice >= v.ProductVariantDTO.Price)
                throw new BusinessException("Sale price must be less than regular price.");
        }

        // Compute aggregate fields
        saveBodyDTO.ProductDTO.Price = saveBodyDTO.OrderedProductVariantsSaveBodyDTO[0]
            .ProductVariantDTO.Price;
        saveBodyDTO.ProductDTO.Stock = saveBodyDTO.OrderedProductVariantsSaveBodyDTO
            .Sum(v => v.ProductVariantDTO.Stock ?? 0);
    }

    protected override async Task OnAfterSaveProductAndReturnMainUIFormDTO(
        ProductSaveBodyDTO saveBodyDTO,
        ProductMainUIFormDTO mainUIFormDTO)
    {
        // Cross-entity service call
        ProductVariantServiceGenerated variantService =
            _deps.ServiceProvider.GetRequiredService<ProductVariantServiceGenerated>();

        // Side effects: indexing, cache invalidation
        await _meilisearchService.IndexProduct(mainUIFormDTO.ProductDTO.Id);
        _storefrontRevalidationService.RevalidateProducts(mainUIFormDTO.ProductDTO.Slug);
    }
}
```
