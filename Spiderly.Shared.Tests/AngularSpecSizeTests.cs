using System.Text.RegularExpressions;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// A size mark in an Angular spec's name (<c>*.medium.spec.ts</c>) is refused. Every Angular spec is small,
    /// <c>*.spec.ts</c>: Karma's Chrome refuses the network whatever the name (<c>karma.conf.js</c>).
    /// </summary>
    public partial class AngularSpecSizeTests
    {
        [Fact]
        public void No_Angular_spec_has_a_size_mark()
        {
            string[] specs = Directory.GetFiles(RepoFiles.FullPath("Angular/projects/spiderly/src"), "*.spec.ts", SearchOption.AllDirectories);

            Assert.NotEmpty(specs);
            Assert.Empty(specs.Where(HasSizeMark));
        }

        [Theory]
        [InlineData("table.spec.ts", false)]
        [InlineData("table.sort.spec.ts", false)]
        [InlineData("table.medium.spec.ts", true)]
        [InlineData("table.sort.large.spec.ts", true)]
        public void A_medium_or_large_name_is_a_size_mark(string spec, bool marked) => Assert.Equal(marked, HasSizeMark(spec));

        private static bool HasSizeMark(string spec) => SizeMark().IsMatch(spec);

        [GeneratedRegex(@"\.(medium|large)\.spec\.ts$")]
        private static partial Regex SizeMark();
    }
}
