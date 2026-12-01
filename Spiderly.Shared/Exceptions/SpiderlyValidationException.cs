using System;
using System.Collections.Generic;

namespace Spiderly.Shared.Exceptions
{
    /// <summary>
    /// Thrown when input fails validation. Mapped to HTTP 422 <c>validation_failed</c>, with
    /// <see cref="Errors"/> as the body's <c>fieldErrors</c>. Each key is a JSON Pointer into the
    /// request body (<see cref="JsonPointer"/>). Build it with <see cref="FieldErrors"/> and
    /// <see cref="FieldErrors.ThrowIfAny"/>; a generated save's <c>Validate{Entity}Async</c> returns a
    /// <see cref="FieldErrors"/> and the save throws it for you.
    /// </summary>
    /// <example>
    /// throw new SpiderlyValidationException(new Dictionary&lt;string, string[]&gt;
    /// {
    ///     ["/productDTO/sku"] = new[] { "SKU already exists." }
    /// });
    /// </example>
    public class SpiderlyValidationException : Exception
    {
        public Dictionary<string, string[]> Errors { get; }

        public SpiderlyValidationException(Dictionary<string, string[]> errors)
            : base("Validation failed.")
        {
            Errors = errors ?? new Dictionary<string, string[]>();
        }

        /// <summary>
        /// A refusal caused by <paramref name="innerException"/>, for example a unique violation of the write.
        /// </summary>
        public SpiderlyValidationException(Dictionary<string, string[]> errors, Exception innerException)
            : base("Validation failed.", innerException)
        {
            Errors = errors ?? new Dictionary<string, string[]>();
        }
    }
}
