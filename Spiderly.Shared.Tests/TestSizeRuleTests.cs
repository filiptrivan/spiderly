using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Spiderly.Tests.Size;

namespace Spiderly.Shared.Tests
{
    /// <summary>
    /// What <see cref="TestSizeTests"/> refuses, over planted tests in this file. xUnit runs no test of a private class, so
    /// no planted test runs. The scan's step into the shipped code has its proof in Spiderly.CLI.Tests: without it, the
    /// trait of <c>AgentSyncIntegrationTests</c>, which starts a process through the CLI's code only, is refused.
    /// </summary>
    public class TestSizeRuleTests(TestSizeRuleTests.CompiledTests compiled) : IClassFixture<TestSizeRuleTests.CompiledTests>
    {
        /// <summary>This project's tests, read once.</summary>
        public sealed class CompiledTests
        {
            internal IReadOnlyList<TestIo.Test> Tests { get; } = TestIo.Read(typeof(TestSizeRuleTests).Assembly.Location);
        }

        [Theory]
        [InlineData(nameof(SmallWithAContext), "DbContext in {0}+SmallWithAContext.Test")]
        [InlineData(nameof(SmallWithAClientInAHelper), "HttpClient in {0}+Helper.Timeout")]
        [InlineData(nameof(SmallWithAProcessAfterAnAwait), "Process in {0}+SmallWithAProcessAfterAnAwait.Test")]
        [InlineData(nameof(SmallWithAFixture), "HttpClient in {0}+Helper.Timeout")]
        [InlineData(nameof(SmallWithAClientInATask), "HttpClient in {0}+SmallWithAClientInATask.Test")]
        public void A_small_test_that_reaches_IO_is_refused(string planted, string reached) =>
            Assert.EndsWith($"Found:\n{Name(planted)}.Test reaches {string.Format(reached, typeof(TestSizeRuleTests).FullName)}", RefusalOf(planted));

        [Theory]
        [InlineData(nameof(MediumClassWithNoIo), "MediumClassWithNoIo is medium")]
        [InlineData(nameof(MediumMethodWithNoIo), "MediumMethodWithNoIo.Test is medium")]
        [InlineData(nameof(LargeWithAContext), "LargeWithAContext is large")]
        public void A_size_that_no_test_under_it_proves_is_refused(string planted, string found) =>
            Assert.EndsWith($"Found:\n{Name(found)}", RefusalOf(planted));

        [Theory]
        [InlineData(nameof(SmallWithNoIo))]
        [InlineData(nameof(MediumWithAContext))]
        public void A_true_size_passes(string planted) => Assert.Null(RefusalOf(planted));

        private string? RefusalOf(string planted)
        {
            List<TestIo.Test> tests = compiled.Tests.Where(test => test.Class == Name(planted)).ToList();
            Assert.NotEmpty(tests);
            return TestSizeTests.Refusal(tests);
        }

        private static string Name(string planted) => $"{typeof(TestSizeRuleTests).FullName}+{planted}";

#pragma warning disable xUnit1000 // Test classes must be public
        private static class Helper
        {
            public static Task<HttpClient> ClientAsync() => Task.FromException<HttpClient>(new InvalidOperationException("Never run."));

            public static TimeSpan Timeout()
            {
                using HttpClient client = new();
                return client.Timeout;
            }
        }

        private sealed class ClientFixture
        {
            public TimeSpan Timeout { get; } = Helper.Timeout();
        }

        private sealed class SmallWithNoIo
        {
            [Fact]
            public void Test() => Assert.Equal(2, 1 + 1);
        }

        private sealed class SmallWithAContext
        {
            [Fact]
            public void Test() => new DbContext(new DbContextOptionsBuilder().Options).Dispose();
        }

        private sealed class SmallWithAClientInAHelper
        {
            [Fact]
            public void Test() => Assert.NotEqual(TimeSpan.Zero, Helper.Timeout());
        }

        private sealed class SmallWithAProcessAfterAnAwait
        {
            [Fact]
            public async Task Test()
            {
                await Task.Yield();
                using Process? _ = Process.Start("true");
            }
        }

        private sealed class SmallWithAFixture : IClassFixture<ClientFixture>
        {
            [Fact]
            public void Test() => Assert.Equal(3, 1 + 2);
        }

        private sealed class SmallWithAClientInATask
        {
            [Fact]
            public async Task Test() => Assert.NotNull(await Helper.ClientAsync());
        }

        [Trait("Size", "medium")]
        private sealed class MediumWithAContext
        {
            [Fact]
            public void Test() => new DbContext(new DbContextOptionsBuilder().Options).Dispose();

            [Fact]
            public void A_test_of_the_class_may_reach_nothing() => Assert.Equal(4, 1 + 3);
        }

        [Trait("Size", "medium")]
        private sealed class MediumClassWithNoIo
        {
            [Fact]
            public void Test() => Assert.Equal(5, 1 + 4);
        }

        private sealed class MediumMethodWithNoIo
        {
            [Fact]
            [Trait("Size", "medium")]
            public void Test() => Assert.Equal(6, 1 + 5);
        }

        [Trait("Size", "large")]
        private sealed class LargeWithAContext
        {
            [Fact]
            public void Test() => new DbContext(new DbContextOptionsBuilder().Options).Dispose();
        }
#pragma warning restore xUnit1000
    }
}
