using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace Core.Tests
{
    /// <summary>
    /// Phase 02A infrastructure test.
    ///
    /// This is the single minimal test added during Phase 02A to verify that the test runner and the
    /// Core project reference work. It is intentionally small: it does not test any migrated
    /// behavior, because Phase 02A does not migrate GrblCore.
    /// </summary>
    public sealed class FoundationTests
    {
        [Fact]
        public void CoreProjectIsBuildableAndReferenced()
        {
            // Verifies the test runner can execute and that the Core project reference resolves.
            // The framework is read from the compiled assembly, so retargeting Core.csproj without
            // updating CoreFoundation.TargetFramework fails here.
            var compiledFor = typeof(Core.CoreFoundation).Assembly
                .GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName;

            Assert.Equal(
                Core.CoreFoundation.TargetFramework.Replace("net", ".NETCoreApp,Version=v"),
                compiledFor);
        }
    }
}