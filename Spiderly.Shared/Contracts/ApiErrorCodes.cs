namespace Spiderly.Shared.Contracts
{
    /// <summary>
    /// Machine-readable error codes returned in <see cref="Spiderly.Shared.DTO.ApiErrorDTO.ErrorCode"/>.
    /// Treat as a public contract — clients (Angular interceptor, storefront middleware,
    /// external API consumers) switch on these values.
    /// </summary>
    public static class ApiErrorCodes
    {
        /// <summary>
        /// The JWT bearer token is missing, malformed, or expired. Returned with HTTP 401
        /// (also surfaced in the <c>WWW-Authenticate</c> header); the client should refresh
        /// the token or re-authenticate.
        /// </summary>
        public const string InvalidToken = "invalid_token";

        /// <summary>
        /// One or more request fields failed server-side validation. Returned with HTTP 422;
        /// the per-field messages are carried in <c>ApiErrorDTO.FieldErrors</c>, each under a JSON
        /// Pointer into the request body.
        /// </summary>
        public const string ValidationFailed = "validation_failed";

        /// <summary>
        /// A database unique constraint (or unique index) was violated — e.g. saving a
        /// duplicate value for a column that must be unique.
        /// </summary>
        public const string UniqueViolation = "unique_violation";

        /// <summary>
        /// A database foreign-key constraint was violated — e.g. referencing a row that does
        /// not exist, or deleting a row that is still referenced by dependent rows.
        /// </summary>
        public const string ForeignKeyViolation = "foreign_key_violation";

        /// <summary>
        /// An optimistic-concurrency check failed — the row was modified by someone else after
        /// it was loaded. The client should reload the latest data and retry.
        /// </summary>
        public const string ConcurrencyConflict = "concurrency_conflict";

        /// <summary>
        /// Login or auto-provisioning was blocked because the account's email address is not
        /// verified (e.g. an external provider returned an unverified email).
        /// </summary>
        public const string EmailNotVerified = "email_not_verified";

        /// <summary>
        /// An external (OAuth) login was attempted for a provider that is not configured on the
        /// server, or that provider's token exchange failed.
        /// </summary>
        public const string ExternalProviderNotConfigured = "external_provider_not_configured";

        /// <summary>
        /// An external (OAuth/OIDC) login was validated but the provider returned no email address
        /// (e.g. the user declined the email permission, or a phone-only Facebook account). Auto-provisioning
        /// needs an email to key the account on, so login is rejected with this code and the client should route
        /// the user to another sign-in method. Distinct from <see cref="EmailNotVerified"/>, which means an
        /// email was returned but not verified.
        /// </summary>
        public const string ExternalEmailMissing = "external_email_missing";

        /// <summary>
        /// A pagination request filtered on a key with no generated filter case. Returned with
        /// HTTP 400; the message names the key and lists the filterable fields. Thrown via
        /// <see cref="Spiderly.Shared.Exceptions.PaginationErrors"/>.
        /// </summary>
        public const string UnknownFilterField = "unknown_filter_field";

        /// <summary>
        /// A pagination request sorted on a field with no generated sort case (misspelled, or a
        /// non-sortable collection column). Returned with HTTP 400; the message names the field and
        /// lists the sortable fields. Thrown via <see cref="Spiderly.Shared.Exceptions.PaginationErrors"/>.
        /// </summary>
        public const string UnknownSortField = "unknown_sort_field";

        /// <summary>
        /// A pagination filter rule used a match mode that is not valid for the field's type.
        /// Returned with HTTP 400. Thrown via <see cref="Spiderly.Shared.Exceptions.PaginationErrors"/>.
        /// </summary>
        public const string InvalidMatchMode = "invalid_match_mode";
    }
}
