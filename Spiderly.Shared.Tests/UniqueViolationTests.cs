using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Npgsql;
using Spiderly.Shared.Attributes.Entity;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Localization;

namespace Spiderly.Shared.Tests;

/// <summary>
/// <see cref="UniqueViolation"/> maps a violated index through the EF model to the fields of the body that
/// was written. Each test breaks a real unique index on SQLite; a PostgreSQL error is built around the same
/// failed entries, since only its constraint name differs. The generated save's use of it runs in
/// <c>UniqueViolationRuntimeTests</c>; the handler's answer in <see cref="SpiderlyExceptionHandlerTests"/>.
/// </summary>
[Trait("Size", "medium")]
public class UniqueViolationTests
{
    public class Book
    {
        public long Id { get; set; }

        public string Isbn { get; set; } = null!;

        [DerivedFrom(nameof(Isbn))]
        public string IsbnKey { get; set; } = null!;
    }

    public class Magazine
    {
        public long Id { get; set; }

        public string Issn { get; set; } = null!;

        public string IssnKey { get; set; } = null!;
    }

    private sealed class LibraryContext(DbContextOptions<LibraryContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Book>().HasIndex(x => x.IsbnKey).IsUnique();
            modelBuilder.Entity<Magazine>().HasIndex(x => x.IssnKey).IsUnique();
        }
    }

    [Fact]
    public async Task DerivedFrom_points_the_error_at_the_source_field_and_a_column_without_it_keeps_its_own_key()
    {
        DbUpdateException book = await WriteBodyClashAsync("Book", new Book { Isbn = "978-1", IsbnKey = "9781" }, new Book { Isbn = "9781", IsbnKey = "9781" });
        DbUpdateException magazine = await WriteBodyClashAsync("Magazine", new Magazine { Issn = "1-2", IssnKey = "12" }, new Magazine { Issn = "12", IssnKey = "12" });

        Assert.Equal(["/bookDTO/isbn"], Keys(Answer(book)));
        Assert.Equal(["/magazineDTO/issnKey"], Keys(Answer(magazine)));
        Assert.Equal(["UniqueValueTaken"], Answer(book)["/bookDTO/isbn"]);
    }

    [Fact]
    public async Task The_message_gets_the_value_of_the_field_the_client_sent()
    {
        DbUpdateException book = await WriteBodyClashAsync("Book", new Book { Isbn = "978-1", IsbnKey = "9781" }, new Book { Isbn = "97-81", IsbnKey = "9781" });

        Dictionary<string, string[]> errors = UniqueViolation.ToValidationException(book, new FirstArgumentLocalizer()).Errors;

        // The clash's own Isbn, not its derived IsbnKey "9781" and not the holder's "978-1".
        Assert.Equal(["97-81"], errors["/bookDTO/isbn"]);
    }

    [Fact]
    public async Task A_PostgreSQL_constraint_name_is_mapped_to_the_EF_index_by_its_database_name()
    {
        DbUpdateException sqlite = await ClashAsync(new Book { Isbn = "978-1", IsbnKey = "9781" }, new Book { Isbn = "9781", IsbnKey = "9781" });
        DbUpdateException postgres = await MarkBodyAsync("Book", new DbUpdateException(
            "update failed",
            new PostgresException("duplicate key", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "IX_Book_IsbnKey"),
            sqlite.Entries));

        Assert.Equal(["/bookDTO/isbn"], Keys(Answer(postgres)));
    }

    [Fact]
    public async Task An_index_the_model_does_not_hold_keeps_a_generic_message_under_the_whole_body()
    {
        DbUpdateException sqlite = await ClashAsync(new Book { Isbn = "978-1", IsbnKey = "9781" }, new Book { Isbn = "9781", IsbnKey = "9781" });
        DbUpdateException postgres = await MarkBodyAsync("Book", new DbUpdateException(
            "update failed",
            new PostgresException("duplicate key", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "ix_made_by_hand"),
            sqlite.Entries));

        Assert.Equal(["UniqueConstraintException"], Answer(postgres)[""]);
    }

    [Fact]
    public void A_foreign_key_violation_is_not_a_unique_violation()
    {
        DbUpdateException foreignKey = new(
            "update failed",
            new PostgresException("violates foreign key", "ERROR", "ERROR", PostgresErrorCodes.ForeignKeyViolation));

        Assert.False(UniqueViolation.Is(foreignKey));
    }

    private static Dictionary<string, string[]> Answer(DbUpdateException exception) =>
        UniqueViolation.ToValidationException(exception, new PassthroughStringLocalizer()).Errors;

    private static string[] Keys(Dictionary<string, string[]> errors) => errors.Keys.Order(StringComparer.Ordinal).ToArray();

    private static async Task<DbUpdateException> WriteBodyClashAsync(string entityName, object holder, object clash)
    {
        DbUpdateException exception = await ClashAsync(holder, clash);
        return await MarkBodyAsync(entityName, exception);
    }

    // Throws the exception through WriteBodyAsync, as a generated Write does, and returns it marked.
    private static async Task<DbUpdateException> MarkBodyAsync(string entityName, DbUpdateException exception) =>
        await Assert.ThrowsAsync<DbUpdateException>(() => UniqueViolation.WriteBodyAsync<int>(entityName, () => throw exception));

    // Stores the holder, then saves the clash and returns its unique violation.
    private static async Task<DbUpdateException> ClashAsync(object holder, object clash)
    {
        using SqliteConnection connection = new("DataSource=:memory:");
        connection.Open();
        DbContextOptions<LibraryContext> options = new DbContextOptionsBuilder<LibraryContext>().UseSqlite(connection).Options;

        using LibraryContext context = new(options);
        context.Database.EnsureCreated();
        context.Add(holder);
        await context.SaveChangesAsync();

        context.Add(clash);
        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.True(UniqueViolation.Is(exception));
        return exception;
    }

    // Answers each key with its first argument, so a test reads the value a message gets.
    private sealed class FirstArgumentLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, arguments[0]?.ToString() ?? "");

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
