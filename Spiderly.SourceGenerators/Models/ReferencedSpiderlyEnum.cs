using System;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Models
{
    /// <summary>
    /// A <c>[SpiderlyEnum]</c> enum of a referenced assembly (for example <c>Spiderly.Shared.Media.UploadStatusCodes</c>).
    /// The syntax path cannot see it, so <see cref="Shared.ReferencedAssemblyAnalyzer.GetSpiderlyEnumsFromCompilation"/>
    /// reads it from the compilation's metadata. Value equality keeps the incremental pipeline cached
    /// while no referenced enum changes.
    /// </summary>
    public sealed class ReferencedSpiderlyEnum : IEquatable<ReferencedSpiderlyEnum>
    {
        public string Name { get; set; } = null!;

        public string Namespace { get; set; } = null!;

        public List<SpiderlyEnumItem> Items { get; set; } = new();

        /// <summary>The C# using alias that lets generated code name the enum by its short name, as it names an app's own enum.</summary>
        public string UsingAlias => $"using {Name} = {Namespace}.{Name};";

        public bool Equals(ReferencedSpiderlyEnum? other)
        {
            if (other is null)
                return false;

            return Name == other.Name
                && Namespace == other.Namespace
                && Items.Select(i => (i.Name, i.Value)).SequenceEqual(other.Items.Select(i => (i.Name, i.Value)));
        }

        public override bool Equals(object? obj) => Equals(obj as ReferencedSpiderlyEnum);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + Name.GetHashCode();
                hash = hash * 31 + Namespace.GetHashCode();
                foreach (SpiderlyEnumItem item in Items)
                    hash = hash * 31 + item.Name.GetHashCode();
                return hash;
            }
        }
    }
}
