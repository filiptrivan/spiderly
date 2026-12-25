---
name: file-storage
description: Configure file storage providers and blob upload behavior in Spiderly. Use when setting up storage for entity blob properties, choosing a built-in adapter, writing a custom adapter, or troubleshooting file upload issues.
---

# File Storage

## How storage is selected

Per blob property. Decorate a string property with a `StorageAttribute` subclass; the source generator emits upload/delete code that resolves the matching `IFileManager` adapter from DI for that property only. There is no global storage registration — every blob property declares which adapter it goes through.

## Built-in adapters

Spiderly ships three built-in adapters and matching attributes:

| Adapter | Attribute | Best for | Returns |
| --- | --- | --- | --- |
| `DiskStorageService` | `[DiskStorage]` | Local development | File key |
| `S3PublicStorageService` | `[S3PublicStorage]` | CDN-served images, public assets | Full public URL |
| `S3PrivateStorageService` | `[S3PrivateStorage]` | Private documents, signed-URL access | S3 key |

All three implement `Spiderly.Shared.Interfaces.IFileManager`.

`S3PrivateStorageService.SignUploadUrlAsync` also signs a URL for a browser's direct PUT to the private bucket. Its XML doc and the website's "Signed upload URL" section tell its rules.

## Entity property declaration

```csharp
public class Brand : BusinessObject<int>
{
    [S3PublicStorage]
    [AcceptedFileTypes("image/*")]
    [MaxFileSize(2_000_000)]
    [StringLength(1000, MinimumLength = 1)]
    public string LogoUrl { get; set; }
}

public class WarrantyRegistration : BusinessObject<long>
{
    [S3PrivateStorage]
    [AcceptedFileTypes("image/jpeg", "image/png", "application/pdf")]
    [MaxFileSize(10_000_000)]
    [StringLength(1000, MinimumLength = 1)]
    public string ReceiptImageUrl { get; set; }
}
```

`[StorageAttribute]` subclasses replace the legacy `[BlobName]` marker — presence of any subclass is what marks a string property as a blob.

| Attribute | Level | Purpose |
| --- | --- | --- |
| `[DiskStorage]` / `[S3PublicStorage]` / `[S3PrivateStorage]` | Property | Routes uploads through the matching adapter |
| `[AcceptedFileTypes("mime/type", ...)]` | Property | **Required on every blob property** — MIME-type whitelist. Build error `SPIDERLY014` if missing. No default. |
| `[MaxFileSize(N)]` | Property | Max bytes (default: 20MB) |
| `[ImageWidth(N)]` / `[ImageHeight(N)]` | Property | Validate exact image dimensions |

## DI registration

Spiderly's source generator emits `_deps.ServiceProvider.GetRequiredService<TConcrete>()` per blob property, so each adapter you use must be discoverable by its concrete type.

`DiskStorageService` is pre-registered by the `spiderly init` template in `AppServiceExtensions.AddAppServices` (it's the dev default and has no external dependencies). When you opt in to S3, register the adapters you reference there:

```csharp
// In your AppServiceExtensions.cs
services.AddSingleton<S3PublicStorageService>();
services.AddSingleton<S3PrivateStorageService>();
```

The storage services are stateless wrappers around external clients (the `IAmazonS3` instance for S3, the local filesystem for Disk) — `Singleton` avoids per-resolve constructor work like the `Directory.CreateDirectory` call in `DiskStorageService`.

The S3 client itself is registered separately (one `IAmazonS3` shared by both S3 adapters):

```csharp
services.AddSingleton<IAmazonS3>(sp =>
{
    IConfiguration configuration = sp.GetRequiredService<IConfiguration>();
    AmazonS3Config s3Config = new AmazonS3Config
    {
        ServiceURL = configuration.GetValue<string>($"{Spiderly.Shared.Settings.ConfigurationSection}:S3ServiceUrl"),
        ForcePathStyle = true,
        AuthenticationRegion = "auto",
    };

    return new AmazonS3Client(
        new BasicAWSCredentials(
            configuration.GetValue<string>($"{Spiderly.Shared.Settings.ConfigurationSection}:S3AccessKey"),
            configuration.GetValue<string>($"{Spiderly.Shared.Settings.ConfigurationSection}:S3SecretKey")
        ),
        s3Config
    );
});
```

## Configuration (`appsettings.json`)

```json
{
  "AppSettings": {
    "Spiderly.Shared": {
      "S3BucketName": "my-bucket",
      "S3PublicEndpoint": "https://cdn.example.com"
    }
  }
}
```

S3 credentials (`S3AccessKey`, `S3SecretKey`, `S3ServiceUrl`) are app-specific settings, not in `Spiderly.Shared`.

## Writing a custom storage adapter

Spiderly ships only the three adapters above. Other backends (Cloudinary, Azure Blob, Backblaze, on-prem MinIO, …) are written by the consumer:

1. Implement `IFileManager`:

   ```csharp
   public class MyCustomStorageService : IFileManager
   {
       public Task<string> PutAsync(string key, Stream content) { /* impl */ }
       public string AddressOf(string key) { /* impl */ }
       public string? KeyOf(string address) { /* impl */ }
       public Task<bool> ExistsAsync(string key) { /* one HEAD */ }
       public Task DeleteAsync(string address) { /* one file, never a listing */ }
       public Task<string?> GetFileDataAsync(string key) { /* impl */ }
   }
   ```

2. Subclass `StorageAttribute`, passing your service type to the base constructor:

   ```csharp
   public sealed class MyCustomStorageAttribute : StorageAttribute
   {
       public MyCustomStorageAttribute() : base(typeof(MyCustomStorageService)) { }
   }
   ```

3. Register the service in DI:

   ```csharp
   services.AddTransient<MyCustomStorageService>();
   ```

4. Use the attribute on entity properties:

   ```csharp
   [MyCustomStorage]
   [AcceptedFileTypes("image/*")]
   [StringLength(1000, MinimumLength = 1)]
   public string Photo { get; set; }
   ```

The source generator detects custom storage attributes by the convention "attribute name ends with `Storage`" — so `MyCustomStorageAttribute` is treated as a blob marker automatically. The generator's auto-resolution of the field name is currently hard-coded for the three built-ins; for custom adapters, the generated code emits a marker comment indicating it can't dispatch — you'll need to inject your custom service directly into hand-written upload paths instead of relying on Spiderly's auto-CRUD endpoints. (Open issue: extend the source generator to read `StorageAttribute.ServiceType` from the subclass's base initializer to support fully-automatic custom-adapter routing.)

## Upload flow

Generated methods per blob property (Spiderly 21):

```
1. POST Upload{Property}For{Entity}  (form fields: file, optional name; ?dryRun=true)
2.   → OnBefore{Property}BlobFor{Entity}UploadIsAuthorized(file)
3.   → AuthorizationService.Authorize{Property}For{Entity}UploadAndThrow()  ← the Insert OR the Update permission
4.   → Helper.ValidateUploadedFile (size + [AcceptedFileTypes] whitelist + content inspection)
5.   → IMediaStore.PutAsync(bytes, MediaColumn, name)   (DryRunPutAsync for ?dryRun=true)
6.       → the app's size limits, then its Upload rule (MediaStoreOptions.UploadRule; without one the bytes stay)
7.       → the column's own check: ValidateImageFor{Property}Of{Entity}(bytes), raster pictures only
8.       → key {prefix}/{slug(name)}-{16 hex of SHA-256}.{ext}, put once, pending Upload record
9.   → answers UploadedFileDTO { url, width, height }  (width/height null for a file that is no picture)
```

The upload reads neither an id nor an extension from the file's name, and stages nothing under `_tmp/`. The address is
final: the save writes it and moves nothing. The admin's file and editor controls send the form's display name as
`name`.

The media store is registered by the generated `AddEntityServices` of an app with a blob column. The app opts in to
Upload records, the holders function, the Upload rule, the size limits and the nightly sweep with
`spiderly.AddMediaStore<TUploadRecord, TAddressHolders>(options)` and `app.SpiderlyUseMediaSweepRecurringJob()`.
Without it, uploads still work, with no record and no sweep.

### File-type validation semantics

`Helper.ValidateFileSignature` enforces the `[AcceptedFileTypes]` whitelist server-side:

- MIME entries (`"image/png"`) must match the declared content type — exactly, or by prefix for type wildcards (`"image/*"`).
- Extension entries (`".pdf"` — leading dot, no `/`) only widen the UI file picker; always pair them with the MIME type.
- Binary types are then verified against the stream's **magic bytes** (Mime-Detective), so a spoofed `Content-Type` header is rejected.
- `image/svg+xml` has no magic bytes — it is validated **structurally** instead: must parse as XML with an `<svg>` root, and active content (script elements, `on*` event attributes, `javascript:` hrefs, `foreignObject`) is rejected.
- Every refusal of an upload is an HTTP 422 `validation_failed`, with the localized message in `fieldErrors` under `/file` (`Helper.UploadedFileFieldPointer`): the file check, a size limit, the Upload rule, the column's own check, and a raster picture the image reader cannot read. Never a 500.
- `Helper.ValidateFileSize` and `Helper.ValidateFileSignature` throw `BusinessException` (HTTP 400) when an app's own code calls them.

Inline editor image uploads (`Upload{Property}ImageFor{Entity}` for `[Editor]`/`[Markdown]` + `[S3PublicStorage]` properties) take the same path and answer the same `UploadedFileDTO`. An SVG's size is best-effort (`Helper.GetSvgDimensions`: root width/height, then viewBox, else null).

On save, the save's file step (`SaveFileStep`) refuses an address that is not on the column's host or lies under a
`_tmp/` folder ("upload again"), marks each written address used, and after the commit deletes a replaced or deleted
row's file that no row holds (`IMediaAddressHolders`). A `[RetainReplacedBlobs]` column keeps its replaced files.

## Upload hooks

Override in your entity service class:

```csharp
// Runs before the upload is authorized; sees only the file.
public override Task OnBeforeMainImageBlobForProductUploadIsAuthorized(IFormFile file) =>
    file.Length == 0 ? throw new BusinessException("The file is empty.") : Task.CompletedTask;

// The column's own check of a raster picture, after the Upload rule. A BusinessException is a 422 at /file.
public override Task ValidateImageForMainImageOfProduct(byte[] bytes)
{
    ImageSize size = ImageReader.Identify(bytes).Size;
    return size.Width * 9 != size.Height * 16 ? throw new BusinessException("The banner must be 16:9.") : Task.CompletedTask;
}
```

With `[ImageWidth(N)]` / `[ImageHeight(N)]` the generated `ValidateImageFor…` checks the exact size
(`Helper.ValidateUploadedImageDimensions`). A treatment for every upload of the app (a format, metadata removal, an
upright turn) belongs in the one Upload rule (`MediaStoreOptions.UploadRule`), not in a column hook.

### Helper.ValidateImageDimensions

```csharp
public static async Task ValidateImageDimensions(
    Stream imageStream,
    int width = 0,   // 0 = skip width check
    int height = 0,  // 0 = skip height check
    IStringLocalizer? localizer = null
)
```

Throws `BusinessException` (localized, shown to the user) if dimensions don't match exactly, or with the key `ImageCannotBeRead` if the image cannot be read. The generated default, `Helper.ValidateUploadedImageDimensions`, turns it into a 422 under `/file`.

## Storage keys

The media store keys a file `{prefix}/{slug(name)}-{16 hex of SHA-256}.{ext}`, or `{prefix}/{16 hex}.{ext}` without a
name (`BlobKeyConventions.BuildContentKey`). `{prefix}` is `{Entity}/{Property}` (an editor's images:
`{Entity}/{Property}Image`) unless `[…Storage(KeyPrefix = "…")]` sets another. The same bytes and name give the same
key, so a retry puts no second file. No job lists a bucket: the Upload record and the holders function decide each
delete.
