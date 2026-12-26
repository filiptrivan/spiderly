using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Compares two <see cref="ImmutableArray{T}"/> by their items. <see cref="ImmutableArray{T}"/> compares by
    /// reference, so a value built from <c>CompilationProvider</c> would rerun every generator on each keystroke.
    /// </summary>
    internal sealed class ImmutableArraySequenceComparer<T> : IEqualityComparer<ImmutableArray<T>>
    {
        public static readonly ImmutableArraySequenceComparer<T> Instance = new();

        private ImmutableArraySequenceComparer()
        {
        }

        public bool Equals(ImmutableArray<T> x, ImmutableArray<T> y)
        {
            if (x.IsDefault || y.IsDefault)
                return x.IsDefault == y.IsDefault;

            return x.SequenceEqual(y);
        }

        public int GetHashCode(ImmutableArray<T> obj)
        {
            if (obj.IsDefault)
                return 0;

            unchecked
            {
                int hash = 17;
                foreach (T item in obj)
                    hash = hash * 31 + EqualityComparer<T>.Default.GetHashCode(item!);
                return hash;
            }
        }
    }
}
