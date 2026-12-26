using System;
using System.Collections.Generic;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Spiderly.Shared.Authorization;
using Spiderly.Shared.Exceptions;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// Pins the single source of truth for exception classification. <see cref="SpiderlyExceptionHandler"/>
    /// consumes <see cref="SpiderlyExceptionClassifier.GetLogLevel"/>, and error-tracker integrations
    /// (e.g. a consumer's Sentry <c>beforeSend</c>) consume <see cref="SpiderlyExceptionClassifier.IsExpected"/>,
    /// so the "what reaches the error tracker" rule can't drift from the handler's logging.
    /// </summary>
    public class SpiderlyExceptionClassifierTests
    {
        public static IEnumerable<object[]> ExpectedExceptions => new List<object[]>
        {
            new object[] { new BusinessException("Out of stock"), LogLevel.Information },
            new object[] { new SpiderlyValidationException(new Dictionary<string, string[]>()), LogLevel.Information },
            new object[] { new ValidationException("Validation failed"), LogLevel.Information },
            new object[] { new ExpiredVerificationException(), LogLevel.Information },
            new object[] { new SecurityTokenException("Token expired"), LogLevel.Information },
            new object[] { new UnauthorizedException(), LogLevel.Warning },
            // A machine principal reaching a human-only path is "this caller may not do this", not a server
            // fault: it must degrade to a 403 like any other authorization refusal, not page someone with a
            // 500. Reachable in normal operation the moment a partner key is issued a role that covers an
            // identity-scoped endpoint.
            new object[] { new PrincipalKindMismatchException(PrincipalKinds.ApiKey), LogLevel.Warning },
            new object[] { new DbUpdateConcurrencyException(), LogLevel.Warning },
            new object[] { DbUpdate("23505"), LogLevel.Information }, // PostgreSQL unique violation: a 422 field error
            // SQLite unique violation (SQLITE_CONSTRAINT_UNIQUE): the same 422.
            new object[] { new DbUpdateException("update failed", new Microsoft.Data.Sqlite.SqliteException("UNIQUE constraint failed: Book.Isbn", 19, 2067)), LogLevel.Information },
            new object[] { DbUpdate("23503"), LogLevel.Warning }, // foreign_key_violation
            // SQLite foreign key violation (SQLITE_CONSTRAINT_FOREIGNKEY): the same 409.
            new object[] { new DbUpdateException("update failed", SqliteForeignKey()), LogLevel.Warning },
            // The same two with no DbUpdateException around them: see GetDbConstraintErrorCode.
            new object[] { Postgres("23503"), LogLevel.Warning },
            new object[] { SqliteForeignKey(), LogLevel.Warning },
        };

        public static IEnumerable<object[]> ReportableExceptions => new List<object[]>
        {
            new object[] { new SecurityViolationException("File content mismatch") },
            new object[] { new InvalidOperationException("Synchronous operations are disallowed") },
            new object[] { DbUpdate("42P01") }, // undefined_table — a real bug, not a constraint
            new object[] { Postgres("42P01") },
            new object[] { new DbUpdateException("fail", new InvalidOperationException("boom")) },
        };

        [Theory]
        [MemberData(nameof(ExpectedExceptions))]
        public void Expected_exceptions_log_below_error_and_are_not_reported(Exception exception, LogLevel expectedLevel)
        {
            Assert.Equal(expectedLevel, SpiderlyExceptionClassifier.GetLogLevel(exception));
            Assert.True(SpiderlyExceptionClassifier.IsExpected(exception));
        }

        [Theory]
        [MemberData(nameof(ReportableExceptions))]
        public void Reportable_exceptions_log_at_error_and_are_reported(Exception exception)
        {
            Assert.Equal(LogLevel.Error, SpiderlyExceptionClassifier.GetLogLevel(exception));
            Assert.False(SpiderlyExceptionClassifier.IsExpected(exception));
        }

        private static DbUpdateException DbUpdate(string sqlState) =>
            new("update failed", Postgres(sqlState));

        private static PostgresException Postgres(string sqlState) =>
            new("dup", "ERROR", "ERROR", sqlState);

        private static Microsoft.Data.Sqlite.SqliteException SqliteForeignKey() =>
            new("FOREIGN KEY constraint failed", 19, 787);
    }
}
