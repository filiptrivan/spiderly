using System.Collections.Generic;
using System.Linq;
using FluentValidation.Results;

namespace Spiderly.Shared.Exceptions
{
    /// <summary>
    /// The refusals of one request. Each message sits under a JSON Pointer into the request body
    /// (RFC 6901), the key form that RFC 9457 suggests, for example <c>/orderedItemsSaveBodyDTO/2/itemDTO/code</c>,
    /// so a client puts each message on its field without parsing the key.
    /// </summary>
    /// <example>
    /// protected override async Task&lt;FieldErrors&gt; ValidateProductAsync(ProductSaveBodyDTO saveBodyDTO)
    /// {
    ///     FieldErrors fieldErrors = new();
    ///     if (await CodeIsTakenAsync(saveBodyDTO.ProductDTO.Code))
    ///         fieldErrors.Add(JsonPointer.Child(JsonPointer.Child("", nameof(saveBodyDTO.ProductDTO)), nameof(ProductDTO.Code)), "This code is taken.");
    ///     return fieldErrors;
    /// }
    /// </example>
    public sealed class FieldErrors
    {
        private readonly Dictionary<string, List<string>> _messagesByPointer = new();

        /// <summary>
        /// True when no refusal is held.
        /// </summary>
        public bool IsEmpty => _messagesByPointer.Count == 0;

        /// <summary>
        /// Adds one message under <paramref name="pointer"/>. The empty pointer is the whole body.
        /// </summary>
        public void Add(string pointer, string message)
        {
            if (!_messagesByPointer.TryGetValue(pointer, out List<string>? messages))
            {
                messages = new List<string>();
                _messagesByPointer[pointer] = messages;
            }

            messages.Add(message);
        }

        /// <summary>
        /// Adds each refusal of <paramref name="nested"/>, whose pointers are relative to the body at
        /// <paramref name="pointer"/>.
        /// </summary>
        public void Add(string pointer, FieldErrors nested)
        {
            foreach (KeyValuePair<string, List<string>> entry in nested._messagesByPointer)
            {
                foreach (string message in entry.Value)
                    Add(pointer + entry.Key, message);
            }
        }

        /// <summary>
        /// Adds each failure of a FluentValidation <paramref name="result"/> of the body at
        /// <paramref name="pointer"/>, its property path turned into a pointer.
        /// </summary>
        public void Add(string pointer, ValidationResult result)
        {
            foreach (ValidationFailure failure in result.Errors)
                Add(pointer + JsonPointer.FromPropertyPath(failure.PropertyName), failure.ErrorMessage);
        }

        /// <summary>
        /// The refusals as the <c>fieldErrors</c> of a 422 answer: each pointer with its messages.
        /// </summary>
        public Dictionary<string, string[]> ToDictionary() =>
            _messagesByPointer.ToDictionary(x => x.Key, x => x.Value.ToArray());

        /// <summary>
        /// Throws a <see cref="SpiderlyValidationException"/> (a 422 <c>validation_failed</c>) when a
        /// refusal is held.
        /// </summary>
        public void ThrowIfAny()
        {
            if (!IsEmpty)
                throw new SpiderlyValidationException(ToDictionary());
        }
    }
}
