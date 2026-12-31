namespace Core
{
    /// <summary>
    /// Portable foundation marker.
    ///
    /// This file exists to establish that the Core project is buildable, portable and referenced by
    /// the test project. It is intentionally minimal: Phase 02A does not migrate GrblCore, serial
    /// communication, imaging or rendering code.
    /// </summary>
    public static class CoreFoundation
    {
        public const string TargetFramework = "net11.0";
        public const string Repository = "lasergrbl-native";

        /// <summary>
        /// Verifies the portable foundation is available.
        /// </summary>
        public static void EnsureFoundationAvailable()
        {
            if (string.IsNullOrEmpty(TargetFramework))
                throw new InvalidOperationException("Target framework is not configured.");
        }
    }
}