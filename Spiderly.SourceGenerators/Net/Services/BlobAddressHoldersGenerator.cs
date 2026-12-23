using Spiderly.SourceGenerators.Models;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the app's holders check (<c>BlobAddressHolders</c>): whether any row holds an address in any blob
    /// column of the app. It is the default <c>IMediaAddressHolders</c>, so a new blob column joins it with no code by
    /// hand. It reads no editor column, since an editor column's value is HTML.
    /// </summary>
    internal static class BlobAddressHoldersGenerator
    {
        internal const string ClassName = "BlobAddressHolders";

        internal static string GetClass(List<SpiderlyClass> allEntities, string basePartOfNamespace)
        {
            List<string> checks = allEntities
                .Where(entity => !entity.IsAbstract)
                .OrderBy(entity => entity.Name, System.StringComparer.Ordinal)
                .SelectMany(entity => ServiceBlobSaveGenerator.GetFileColumns(entity).Select(property => $$"""
            if (await _context.DbSet<global::{{entity.Namespace}}.{{entity.Name}}>().AnyAsync(x => x.{{property.Name}} == address, cancellationToken))
                return true;
""")).ToList();

            string body = checks.Any()
                ? $$"""
        public virtual async Task<bool> IsHeldAsync(string address, CancellationToken cancellationToken)
        {
{{string.Join("\n", checks)}}
            return false;
        }
"""
                : """
        public virtual Task<bool> IsHeldAsync(string address, CancellationToken cancellationToken) => Task.FromResult(false);
""";

            return $$"""
using Microsoft.EntityFrameworkCore;
using Spiderly.Shared.Interfaces;
using System.Threading;
using System.Threading.Tasks;

namespace {{basePartOfNamespace}}.Services
{
    /// <summary>
    /// The holders check over every blob column of the app: whether any row holds <c>address</c>. It is the default
    /// holders function (<see cref="IMediaAddressHolders"/>). An app with more holders, such as an address copied
    /// into another column, registers its own function, which may call this one.
    /// </summary>
    public class {{ClassName}} : IMediaAddressHolders
    {
        private readonly IApplicationDbContext _context;

        public {{ClassName}}(IApplicationDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc/>
{{body}}
    }
}
""";
        }
    }
}
