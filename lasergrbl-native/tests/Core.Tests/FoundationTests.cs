using Xunit;

namespace Core.Tests
{
    /// <summary>
    /// Phase 02A infrastructure test.
    ///
    /// This is the single minimal test added during Phase 02A to verify that the test runner and the
    /// <see cref="Core.Core"/> project reference work. It is intentionally small: it does not test
    /// any migrated behavior, because Phase 02A does not migrate GrblCore.
    /// </summary>
    public sealed class FoundationTests
    {
        [Fact]
        public void CoreProjectIsBuildableAndReferenced()
        {
            // Verifies the test runner can execute and that the Core project reference resolves.
            Assert.NotNull(typeof(Core.CoreFoundation));
            Assert.Equal("net11.0", Core.CoreFoundation.TargetFramework);
        }
    }
}