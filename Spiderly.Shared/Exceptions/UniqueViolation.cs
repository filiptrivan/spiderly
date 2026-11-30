using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Npgsql;
using Spiderly.Shared.Attributes.Entity;
using Spiderly.Shared.Extensions;

namespace Spiderly.Shared.Exceptions
{
    /// <summary>
    /// Turns a unique violation of a save into the 422 that its validator gives. A generated save writes
    /// through <see cref="WriteAsync{T}"/>: when the write breaks a unique index, the save is rolled back
    /// and never retried. Then Normalize, the generated validators and Validate run again in a new scope,
    /// so a holder committed after the first Validate gets the answer of a plain clash. When they do not
    /// refuse, <see cref="ToValidationException"/> answers a field error with the message key
    /// <c>UniqueValueTaken</c> under each field of the violated index, with no query.
    /// </summary>
    public static class UniqueViolation
    {
        private const string BodyPointerKey = "Spiderly.UniqueViolation.BodyPointer";
        private const string BodyEntityKey = "Spiderly.UniqueViolation.BodyEntity";

        // SQL Server names the index in its message only: 2601 "… with unique index 'IX_Book_Isbn'. …",
        // 2627 "Violation of UNIQUE KEY constraint 'AK_Book_Isbn'. …".
        private static readonly Regex SqlServerIndexName = new(@"(?:unique index|constraint) '([^']+)'", RegexOptions.IgnoreCase);

        // SQLite names the columns only: "UNIQUE constraint failed: Book.Isbn, Book.Edition".
        private static readonly Regex SqliteColumns = new(@"UNIQUE constraint failed: ([^']+)");

        private const int SqlServerUniqueConstraint = 2627;
        private const int SqlServerUniqueIndex = 2601;
        private const int SqliteConstraintUnique = 2067;
        private const int SqliteConstraintPrimaryKey = 1555;

        /// <summary>
        /// True when <paramref name="exception"/> is a <see cref="DbUpdateException"/> whose database error
        /// is a unique violation (PostgreSQL, SQL Server or SQLite).
        /// </summary>
        public static bool Is(Exception exception) => exception is DbUpdateException { InnerException: var inner } && inner switch
        {
            PostgresException pg => pg.SqlState == PostgresErrorCodes.UniqueViolation,
            SqlException sql => sql.Number is SqlServerUniqueConstraint or SqlServerUniqueIndex,
            SqliteException sqlite => sqlite.SqliteExtendedErrorCode is SqliteConstraintUnique or SqliteConstraintPrimaryKey,
            _ => false,
        };

        /// <summary>
        /// Runs the Write step of a save. When it breaks a unique index, it runs
        /// <paramref name="normalizeAndValidate"/> with the services of a new scope (a new database context),
        /// which throws the 422 of a refusal. When that passes, it throws <see cref="ToValidationException"/>.
        /// The write is never run again.
        /// </summary>
        /// <example>
        /// return await UniqueViolation.WriteAsync(
        ///     () =&gt; WriteBookAndReturnMainUIFormDTO(saveBodyDTO),
        ///     scoped =&gt; scoped.GetRequiredService&lt;BookServiceGenerated&gt;().NormalizeAndValidateBookSaveBodyAsync(saveBodyDTO),
        ///     _deps.ServiceProvider,
        ///     _deps.Localizer);
        /// </example>
        public static async Task<T> WriteAsync<T>(
            Func<Task<T>> write,
            Func<IServiceProvider, Task> normalizeAndValidate,
            IServiceProvider serviceProvider,
            IStringLocalizer localizer)
        {
            try
            {
                return await write();
            }
            catch (DbUpdateException ex) when (Is(ex))
            {
                // The new scope's context opens its own transaction, never the caller's (a caller may hold
                // one around the save, still open here).
                await using (AsyncServiceScope scope = serviceProvider.CreateAsyncScope())
                    await ApplicationDbContextExtensions.OutsideAmbientTransactionAsync(() => normalizeAndValidate(scope.ServiceProvider));

                throw ToValidationException(ex, localizer);
            }
        }

        /// <summary>
        /// Runs the write of one save body of <paramref name="entityName"/>. A unique violation inside it is
        /// marked with that body, so its field errors point into it. A body written inside another keeps the
        /// innermost mark.
        /// </summary>
        public static async Task<T> WriteBodyAsync<T>(string entityName, Func<Task<T>> write)
        {
            try
            {
                return await write();
            }
            catch (DbUpdateException ex) when (Is(ex))
            {
                if (!ex.Data.Contains(BodyEntityKey))
                {
                    ex.Data[BodyEntityKey] = entityName;
                    ex.Data[BodyPointerKey] = "";
                }

                throw;
            }
        }

        /// <summary>
        /// Runs a write of the save body at <paramref name="pointer"/> below the current body, for example an
        /// ordered item at <c>/orderedChaptersSaveBodyDTO/2</c>. A unique violation inside it points below it.
        /// </summary>
        public static async Task<T> WriteUnderAsync<T>(string pointer, Func<Task<T>> write)
        {
            try
            {
                return await write();
            }
            catch (DbUpdateException ex) when (Is(ex))
            {
                if (ex.Data[BodyPointerKey] is string bodyPointer)
                    ex.Data[BodyPointerKey] = pointer + bodyPointer;

                throw;
            }
        }

        /// <summary>
        /// The 422 of a unique violation that no validator refused. It finds the violated index in the EF
        /// model (by <c>GetDatabaseName()</c>, or by its columns on SQLite), takes the clashing values from
        /// the failed entry, and puts the message <c>UniqueValueTaken</c> under the pointer of each field of
        /// the index. A column under <see cref="DerivedFromAttribute"/> gives its source field and its value. When the
        /// model does not hold the index, or the entry is not the body that was written, the message is the
        /// generic <c>UniqueConstraintException</c> under the empty pointer (the whole body).
        /// </summary>
        public static SpiderlyValidationException ToValidationException(DbUpdateException exception, IStringLocalizer localizer)
        {
            FieldErrors fieldErrors = new();
            string? bodyEntity = exception.Data[BodyEntityKey] as string;
            string? bodyPointer = exception.Data[BodyPointerKey] as string;

            // A generated Write saves one row of its body for each SaveChanges, so the body's entry is the one
            // that failed. Only an entry of the marked body's entity has fields in the request.
            foreach (EntityEntry entry in exception.Entries.Where(x => bodyEntity != null && x.Metadata.ClrType.Name == bodyEntity))
            {
                IReadOnlyList<IProperty>? properties = FindViolatedProperties(entry.Metadata, exception.InnerException);
                if (properties == null || bodyPointer == null)
                    continue;

                string dtoPointer = JsonPointer.Child(bodyPointer, $"{bodyEntity}DTO");
                foreach (IProperty property in properties)
                {
                    string fieldName = GetFieldName(entry, property);
                    object? value = entry.Property(fieldName).CurrentValue;
                    fieldErrors.Add(JsonPointer.Child(dtoPointer, fieldName), localizer["UniqueValueTaken", value ?? ""]);
                }

                return new SpiderlyValidationException(fieldErrors.ToDictionary(), exception);
            }

            fieldErrors.Add("", localizer["UniqueConstraintException"]);
            return new SpiderlyValidationException(fieldErrors.ToDictionary(), exception);
        }

        // The field the body holds: the source of a [DerivedFrom] column when the entity maps it, else the column's own.
        private static string GetFieldName(EntityEntry entry, IProperty property) =>
            property.PropertyInfo?.GetCustomAttribute<DerivedFromAttribute>()?.SourcePropertyName is string source
                && entry.Metadata.FindProperty(source) != null
                ? source
                : property.Name;

        private static IReadOnlyList<IProperty>? FindViolatedProperties(IEntityType entityType, Exception? databaseError)
        {
            IEnumerable<(string? Name, IReadOnlyList<IProperty> Properties)> uniqueIndexes = entityType.GetIndexes()
                .Where(x => x.IsUnique)
                .Select(x => (x.GetDatabaseName(), x.Properties))
                .Concat(entityType.GetKeys().Select(x => (x.GetName(), x.Properties)));

            string? indexName = databaseError switch
            {
                PostgresException pg => pg.ConstraintName,
                SqlException sql => SqlServerIndexName.Match(sql.Message) is { Success: true } match ? match.Groups[1].Value : null,
                _ => null,
            };

            if (indexName != null)
                return uniqueIndexes.FirstOrDefault(x => x.Name == indexName).Properties;

            if (databaseError is SqliteException sqlite && SqliteColumns.Match(sqlite.Message) is { Success: true } columnsMatch)
            {
                string tableName = entityType.GetTableName() ?? "";
                StoreObjectIdentifier table = StoreObjectIdentifier.Table(tableName, entityType.GetSchema());
                HashSet<string> columns = columnsMatch.Groups[1].Value
                    .Split(',', StringSplitOptions.TrimEntries)
                    .Where(x => x.StartsWith(tableName + ".", StringComparison.Ordinal))
                    .Select(x => x.Substring(tableName.Length + 1))
                    .ToHashSet();

                return uniqueIndexes
                    .FirstOrDefault(x => x.Properties.Select(p => p.GetColumnName(table)).ToHashSet().SetEquals(columns))
                    .Properties;
            }

            return null;
        }
    }
}
