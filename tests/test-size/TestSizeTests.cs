namespace Spiderly.Tests.Size
{
    /// <summary>
    /// A test's size is its <c>Size</c> trait, and what the test reaches proves it (<see cref="TestIo"/>). Directory.Build.props
    /// compiles this class into each test project, so each project judges its own tests.
    /// <list type="bullet">
    /// <item>Small, no trait: the test reaches no database context, HTTP client or process.</item>
    /// <item><c>medium</c>: it reaches one on this machine.</item>
    /// </list>
    /// <para>No unit test is large: a test that needs a running app or a database server is a Playwright spec of the CLI test
    /// (<c>tests/e2e-fixtures</c>). A trait holds for all that it stands on, so a class's trait is true when one test of the
    /// class reaches I/O.</para>
    /// </summary>
    public class TestSizeTests
    {
        private const string SmallFix =
            "A small test reaches no database context, HTTP client or process. Test the rule without it, or put "
            + "[Trait(\"Size\", \"medium\")] on the class.";

        private const string MarkFix =
            "The one Size trait is medium, and a test under it reaches a database context, an HTTP client or a process. "
            + "Remove the trait: a test with no trait is small.";

        [Fact]
        public void Every_test_carries_the_size_of_what_it_reaches()
        {
            List<TestIo.Test> tests = TestIo.Read(typeof(TestSizeTests).Assembly.Location).Where(test => test.Runs).ToList();

            // A scan that found no test would pass over nothing.
            Assert.Contains(tests, test => test.Class == typeof(TestSizeTests).FullName);
            // Assert.Null would cut the list of breaks.
            string? refusal = Refusal(tests);
            Assert.True(refusal == null, refusal);
        }

        /// <summary>What refuses the sizes of <paramref name="tests"/>, each rule's fix with what breaks it, or null.</summary>
        internal static string? Refusal(IReadOnlyList<TestIo.Test> tests)
        {
            string? small = Listed(SmallFix, tests
                .Where(test => test.Marks.Count == 0 && test.Io != null)
                .Select(test => $"{test.Class}.{test.Method} reaches {test.Io}"));
            string? marks = Listed(MarkFix, tests
                .SelectMany(test => test.Marks.Select(mark => (Mark: mark, test.Io)))
                .GroupBy(marked => marked.Mark, marked => marked.Io)
                .Where(mark => mark.Key.Size != "medium" || mark.All(io => io == null))
                .Select(mark => $"{mark.Key.Owner} is {mark.Key.Size}"));
            return small == null || marks == null ? small ?? marks : $"{small}\n{marks}";
        }

        private static string? Listed(string fix, IEnumerable<string> breaks)
        {
            string[] found = breaks.Distinct().Order(StringComparer.Ordinal).ToArray();
            return found.Length == 0 ? null : $"{fix} Found:\n{string.Join("\n", found)}";
        }
    }
}
