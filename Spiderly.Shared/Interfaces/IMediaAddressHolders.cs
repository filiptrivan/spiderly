namespace Spiderly.Shared.Interfaces
{
    /// <summary>
    /// The holders function: whether any row holds an address. Every delete of the media store asks it first, so a
    /// file that a page shows is never deleted. The app registers one, with
    /// <c>spiderly.AddMediaStore&lt;TUploadRecord, TAddressHolders&gt;()</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// public sealed class AddressHolders(IApplicationDbContext context) : IMediaAddressHolders
    /// {
    ///     public Task&lt;bool&gt; IsHeldAsync(string address, CancellationToken cancellationToken) =&gt;
    ///         context.DbSet&lt;Brand&gt;().AnyAsync(brand =&gt; brand.LogoUrl == address, cancellationToken);
    /// }
    /// </code>
    /// </example>
    public interface IMediaAddressHolders
    {
        /// <summary>Whether any row holds <paramref name="address"/>.</summary>
        Task<bool> IsHeldAsync(string address, CancellationToken cancellationToken);
    }
}
