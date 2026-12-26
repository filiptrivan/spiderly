using System;
using Spiderly.Shared.Authorization;
using FluentValidation;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Spiderly.Shared.Contracts;

namespace Spiderly.Shared.Exceptions
{
    /// <summary>
    /// Single source of truth for how Spiderly classifies an exception: the log level
    /// <see cref="SpiderlyExceptionHandler"/> records it at, and — derived from that — whether it is an
    /// <em>expected</em>, client-facing condition that an error tracker (Sentry, etc.) should ignore.
    /// The handler consumes <see cref="GetLogLevel"/>, so its logging and this classification can never drift;
    /// error-tracker integrations consume <see cref="IsExpected"/>.
    /// </summary>
    public static class SpiderlyExceptionClassifier
    {
        /// <summary>
        /// The level at which <see cref="SpiderlyExceptionHandler"/> logs the given exception. Expected,
        /// client-facing conditions (mapped to 4xx) are <see cref="LogLevel.Information"/> or
        /// <see cref="LogLevel.Warning"/>; genuine server faults (500) and <see cref="SecurityViolationException"/>
        /// are <see cref="LogLevel.Error"/>. Pure — depends only on <paramref name="exception"/>.
        /// </summary>
        /// <example>
        /// logLevel = SpiderlyExceptionClassifier.GetLogLevel(ex);
        /// </example>
        public static LogLevel GetLogLevel(Exception exception) => exception switch
        {
            BusinessException => LogLevel.Information,
            SpiderlyValidationException => LogLevel.Information,
            ValidationException => LogLevel.Information,
            ExpiredVerificationException => LogLevel.Information,
            SecurityTokenException => LogLevel.Information,
            UnauthorizedException => LogLevel.Warning,
            // A machine principal on a human-only path is an authorization refusal, not a server fault. It
            // derives from InvalidOperationException, so without this arm it would fall through to Error and
            // page someone every time a partner key touches an identity-scoped endpoint.
            PrincipalKindMismatchException => LogLevel.Warning,
            SecurityViolationException => LogLevel.Error,
            // DbUpdateConcurrencyException derives from DbUpdateException — match it FIRST so the
            // constraint check below doesn't (it has no constraint inner) drop it through to Error.
            DbUpdateConcurrencyException => LogLevel.Warning,
            // The handler answers a unique violation as a SpiderlyValidationException (a 422), so it logs as one.
            DbUpdateException dbUpdate when UniqueViolation.Is(dbUpdate) => LogLevel.Information,
            _ when GetDbConstraintErrorCode(exception) != null => LogLevel.Warning,
            _ => LogLevel.Error,
        };

        /// <summary>
        /// True when the exception is an expected, client-facing condition that an error tracker should NOT
        /// treat as a problem (it is handled into a 4xx and logged below <see cref="LogLevel.Error"/>).
        /// False for genuine server faults and <see cref="SecurityViolationException"/>, which are reportable.
        /// Wire this into an error-tracker filter (e.g. Sentry's <c>SetBeforeSend</c>) to suppress expected noise.
        /// </summary>
        /// <example>
        /// options.SetBeforeSend((e, _) =>
        ///     e.Exception != null &amp;&amp; SpiderlyExceptionClassifier.IsExpected(e.Exception) ? null : e);
        /// </example>
        public static bool IsExpected(Exception exception) => GetLogLevel(exception) < LogLevel.Error;

        /// <summary>
        /// Maps a recognized foreign-key constraint violation (PostgreSQL, SQL Server or SQLite) to the matching
        /// <see cref="ApiErrorCodes"/>; returns <c>null</c> for any other exception. It takes both shapes: the
        /// <see cref="DbUpdateException"/> that <c>SaveChanges</c> throws around the provider's exception, and the
        /// bare provider's exception that <c>ExecuteDelete</c> and <c>ExecuteUpdate</c> throw. The single
        /// detector used both to classify the log level above and to build the 409 response body in
        /// <see cref="SpiderlyExceptionHandler"/>. A unique violation is a 422 field error instead:
        /// <see cref="UniqueViolation"/>.
        /// </summary>
        public static string? GetDbConstraintErrorCode(Exception exception)
        {
            Exception? databaseError = exception is DbUpdateException ? exception.InnerException : exception;

            // SQL Server ships no named-constant class for this (unlike Npgsql's PostgresErrorCodes), so keep the int.
            const int sqlServerForeignKey = 547;
            // SQLITE_CONSTRAINT_FOREIGNKEY, an extended code. An int, as UniqueViolation keeps SQLite's unique codes.
            const int sqliteConstraintForeignKey = 787;

            if (databaseError is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
                return ApiErrorCodes.ForeignKeyViolation;

            if (databaseError is SqlException { Number: sqlServerForeignKey })
                return ApiErrorCodes.ForeignKeyViolation;

            if (databaseError is SqliteException { SqliteExtendedErrorCode: sqliteConstraintForeignKey })
                return ApiErrorCodes.ForeignKeyViolation;

            return null;
        }
    }
}
