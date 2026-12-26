using System.Diagnostics;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Exceptions;
using Spiderly.Shared.Interfaces;
using Spiderly.Shared.Localization;
using Spiderly.Shared.Services;

namespace Spiderly.Shared.Tests;

/// <summary>
/// Pins the customer-facing error reference: <c>ApiErrorDTO.TraceId</c> is present exactly when the
/// exception is reportable (<see cref="SpiderlyExceptionClassifier.IsExpected"/> == false), so a reference
/// a user reads to support always points at a findable event and an expected 4xx never looks like an incident.
/// </summary>
public class SpiderlyExceptionHandlerTests
{
    private static SpiderlyExceptionHandler CreateHandler()
    {
        return new SpiderlyExceptionHandler(
            NullLogger<SpiderlyExceptionHandler>.Instance,
            new PassthroughStringLocalizer(),
            new ProductionEnvironment(),
            Options.Create(new TokenKeyOptions()),
            new CookieManager(Options.Create(new CookieSettings())),
            new SpiderlyPrincipalAccessor(new HttpContextAccessor()));
    }

    private static async Task<(int StatusCode, JsonDocument Body)> HandleAsync(Exception exception)
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();

        bool handled = await CreateHandler().TryHandleAsync(context, exception, CancellationToken.None);
        Assert.True(handled);

        context.Response.Body.Position = 0;
        using StreamReader reader = new(context.Response.Body);
        return (context.Response.StatusCode, JsonDocument.Parse(await reader.ReadToEndAsync()));
    }

    public static TheoryData<Exception, int> ReportableExceptions => new()
    {
        { new InvalidOperationException("boom"), StatusCodes.Status500InternalServerError },
        { new SecurityViolationException(), StatusCodes.Status403Forbidden },
    };

    [Theory]
    [MemberData(nameof(ReportableExceptions))]
    public async Task Reportable_error_carries_the_current_trace_id(Exception exception, int expectedStatus)
    {
        using Activity activity = new Activity("test-request").Start();

        (int status, JsonDocument body) = await HandleAsync(exception);

        Assert.Equal(expectedStatus, status);
        Assert.Equal(activity.TraceId.ToString(), body.RootElement.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task Expected_business_exception_omits_the_trace_id()
    {
        using Activity activity = new Activity("test-request").Start();

        (int status, JsonDocument body) = await HandleAsync(new BusinessException("Out of stock."));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.False(body.RootElement.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task Unexpected_500_without_an_ambient_activity_omits_the_trace_id()
    {
        TestActivities.StopAmbient();

        (int status, JsonDocument body) = await HandleAsync(new InvalidOperationException("boom"));

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.False(body.RootElement.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task A_FluentValidation_failure_answers_422_keyed_by_a_JSON_Pointer()
    {
        ValidationException exception = new([new ValidationFailure("OrderedItemsSaveBodyDTO[2].ItemDTO.Code", "Too long.")]);

        (int status, JsonDocument body) = await HandleAsync(exception);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal(
            "Too long.",
            body.RootElement.GetProperty("fieldErrors").GetProperty("/orderedItemsSaveBodyDTO/2/itemDTO/code")[0].GetString());
    }

    [Fact]
    public async Task A_unique_violation_answers_422_validation_failed_not_409()
    {
        DbUpdateException unique = new(
            "update failed",
            new PostgresException("duplicate key", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: "IX_Book_Isbn"));

        (int status, JsonDocument body) = await HandleAsync(unique);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, status);
        Assert.Equal("validation_failed", body.RootElement.GetProperty("errorCode").GetString());
        // No generated Write marked it, so no field is known: the generic message is under the whole body.
        Assert.Equal("UniqueConstraintException", body.RootElement.GetProperty("fieldErrors").GetProperty("")[0].GetString());
    }

    public static TheoryData<Exception> ForeignKeyViolations => new()
    {
        new PostgresException("violates foreign key", "ERROR", "ERROR", PostgresErrorCodes.ForeignKeyViolation),
        // SQLITE_CONSTRAINT_FOREIGNKEY: extended code 787 of primary code 19.
        new SqliteException("FOREIGN KEY constraint failed", 19, 787),
    };

    [Theory]
    [MemberData(nameof(ForeignKeyViolations))]
    public async Task A_foreign_key_violation_keeps_its_409(Exception databaseError)
    {
        await AssertForeignKeyViolationAsync(new DbUpdateException("update failed", databaseError));
    }

    [Theory]
    [MemberData(nameof(ForeignKeyViolations))]
    public async Task A_bare_foreign_key_violation_answers_the_same_409(Exception databaseError)
    {
        await AssertForeignKeyViolationAsync(databaseError);
    }

    /// <summary>
    /// The generated deletes end in these two methods. They delete with <c>ExecuteDeleteAsync</c>, which runs
    /// no <c>SaveChanges</c>, so EF Core throws the provider's exception with no <see cref="DbUpdateException"/> around it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_delete_of_a_row_that_another_row_points_at_answers_409(bool deleteList)
    {
        using SqliteConnection connection = new("DataSource=:memory:");
        connection.Open();
        using ShopContext context = new(new DbContextOptionsBuilder<ShopContext>().UseSqlite(connection).Options);
        context.Database.EnsureCreated();
        context.Add(new Employee { Id = 1, Company = new Company { Id = 1 } });
        await context.SaveChangesAsync();
        ServiceBase service = new(context, new PassthroughStringLocalizer());

        Exception? exception = await Record.ExceptionAsync(() => deleteList
            ? service.DeleteEntitiesAsync<Company, long>([1])
            : service.DeleteEntityAsync<Company, long>(1));

        Assert.NotNull(exception);
        await AssertForeignKeyViolationAsync(exception);
    }

    private static async Task AssertForeignKeyViolationAsync(Exception exception)
    {
        (int status, JsonDocument body) = await HandleAsync(exception);

        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal("foreign_key_violation", body.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal("ForeignKeyConstraintException", body.RootElement.GetProperty("message").GetString());
    }

    private class Company : IBusinessObject<long>
    {
        public long Id { get; set; }
        public int Version { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime ModifiedAt { get; set; }
    }

    private class Employee
    {
        public long Id { get; set; }
        public Company Company { get; set; } = null!;
    }

    private sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options), IApplicationDbContext
    {
        public DbSet<TEntity> DbSet<TEntity>() where TEntity : class => Set<TEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Employee>().HasOne(x => x.Company).WithMany().OnDelete(DeleteBehavior.NoAction);
        }
    }

    private sealed class ProductionEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Spiderly.Shared.Tests";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
