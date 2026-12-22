namespace Spiderly.Shared.Media
{
    /// <summary>
    /// The Upload rule: one function of the whole app that passes the bytes of every Upload
    /// (<see cref="Interfaces.IMediaStore.PutAsync"/>). Set it on <see cref="MediaStoreOptions.UploadRule"/>.
    /// Without one, the bytes stay as they are.
    /// </summary>
    /// <param name="input">The bytes, the column's accepted types and the target format.</param>
    /// <param name="cancellationToken">Cancels the rule.</param>
    /// <returns>The bytes to store and their format, or a refusal (<see cref="UploadRuleResult.Refuse"/>).</returns>
    /// <example>
    /// <code>
    /// options.UploadRule = (input, _) =&gt; Task.FromResult(input.Bytes.Length == 0
    ///     ? UploadRuleResult.Refuse("The file is empty.")
    ///     : UploadRuleResult.Store(input.Bytes, "image/png"));
    /// </code>
    /// </example>
    public delegate Task<UploadRuleResult> UploadRule(UploadRuleInput input, CancellationToken cancellationToken);

    /// <summary>What the media store gives the <see cref="UploadRule"/>.</summary>
    /// <param name="Bytes">The bytes put.</param>
    /// <param name="AcceptedFileTypes">The column's accepted types, for a refusal's text.</param>
    /// <param name="TargetFormat">The media type the caller asks for, or null.</param>
    public sealed record UploadRuleInput(byte[] Bytes, IReadOnlyList<string> AcceptedFileTypes, string? TargetFormat);

    /// <summary>The answer of an <see cref="UploadRule"/>: the bytes to store and their media type, or a refusal.</summary>
    public sealed class UploadRuleResult
    {
        private UploadRuleResult(byte[]? bytes, string? mediaType, string? refusal)
        {
            Bytes = bytes;
            MediaType = mediaType;
            Refusal = refusal;
        }

        /// <summary>The bytes to store; null on a refusal.</summary>
        public byte[]? Bytes { get; }

        /// <summary>The media type of <see cref="Bytes"/>, such as <c>image/jpeg</c>, which gives the key its extension; null on a refusal.</summary>
        public string? MediaType { get; }

        /// <summary>The text a refused caller reads, in a 422 at <c>/file</c>; null when the bytes are stored.</summary>
        public string? Refusal { get; }

        /// <summary>Stores <paramref name="bytes"/>, whose format is <paramref name="mediaType"/>.</summary>
        public static UploadRuleResult Store(byte[] bytes, string mediaType)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
            return new UploadRuleResult(bytes, mediaType, null);
        }

        /// <summary>Refuses the file with <paramref name="message"/>; nothing is put.</summary>
        public static UploadRuleResult Refuse(string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            return new UploadRuleResult(null, null, message);
        }
    }
}
