---
name: upgrade-breaking-changes
description: The breaking changes of Spiderly's public API, and how an app's code follows each one. Use when upgrading an app's Spiderly packages, or when a build after the upgrade cannot find a Spiderly type or member.
---

# Upgrade: breaking changes

Each section is one breaking change, newest first. It names the release that has it, and what an app changes.

## `Helper` is split into one class for each job (the release after 20.0.0)

The `public static class Helper` in `Spiderly.Shared.Helpers` is gone. Each member moved, with its name, its signature and its behavior unchanged, to the class that holds its job. Each new class is in the same namespace, `Spiderly.Shared.Helpers`, so no `using` changes. The generated services name the new classes by themselves.

To upgrade, write the new class in place of Helper in front of each member, as `CallerIdentity.GetCallerKey(httpContext)`:

| Member (once on Helper) | Its class now |
|---|---|
| `WriteToFile`, `MakeFolder`, `FolderOverrideCheck`, `FileOverrideCheck` | `ScaffoldFiles` |
| `AreDatesEqualToSeconds`, `AreIdsDifferent` | `ChangeComparison` |
| `GetObjectIdFromFileName`, `GetFileExtensionFromFileName` | `FileNameParts` |
| `CreateSqlServerConnectionString` | `SqlServerConnectionProbe` |
| `CreatePostgreSQLConnectionString` (both overloads) | `PostgreSQLConnectionProbe` |
| `GetAccessTokenFromHeader`, `HasBearerToken`, `GetAccessTokenFromCookie`, `GenerateJwtSecretKey` | `AccessTokens` |
| `GetIPAddress`, `UnknownIPAddress`, `GetIPAddressOrUnknown`, `GetCallerKey`, `GetAuthenticatedApiKeyId` | `CallerIdentity` |
| `OptimizeImage`, `OptimizeImageWithDimensions`, `ValidateImageDimensions`, `IsOptimizableImage` | `ImageOptimizer` |
| `GetSvgDimensions` | `SvgImage` |
| `UploadedFileFieldPointer`, `ValidateUploadedFile`, `ValidateUploadedImageDimensions`, `OptimizeUploadedImage`, `OptimizeUploadedImageWithDimensions` | `UploadedFileChecks` |
| `ValidateFileSize`, `AlignExtensionWithContent`, `ValidateFileSignature` | `FileContentChecks` |
| `ReadAllBytesAsync` | `StreamBytes` |
| `ExtractImageUrlsFromHtml` | `HtmlImageUrls` |

A comment or a `cref` that names a member on Helper changes the same way.
