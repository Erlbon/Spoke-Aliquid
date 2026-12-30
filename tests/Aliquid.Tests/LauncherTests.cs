// The logon task starts RodaSearchLauncher (Native AOT), which clears the .NET start-up DLL-load variables before it
// runs the helper. This checks the one piece that holds the rule: which variable names count.
using Aliquid.Launch;
using Xunit;

namespace Aliquid.Tests
{
    public sealed class LauncherTests
    {
        [Theory]
        [InlineData("CORECLR_ENABLE_PROFILING")]           // the profiler: a native DLL, read by the host, no managed opt-out
        [InlineData("CORECLR_PROFILER_PATH_64")]
        [InlineData("CORECLR_ENABLE_NOTIFICATION_PROFILERS")]
        [InlineData("DOTNET_STARTUP_HOOKS")]               // a managed DLL
        [InlineData("DOTNET_GCName")]                       // a native GC DLL
        [InlineData("DOTNET_GCPath")]
        [InlineData("complus_gcname")]                      // the legacy alias, any case
        [InlineData("COMPLUS_ZapDisable")]
        public void TheStartUpLoaderVariablesAreCleared(string name) =>
            Assert.True(Launcher.IsRuntimeLoaderVariable(name));

        [Theory]
        [InlineData("PATH")]
        [InlineData("TEMP")]
        [InlineData("USERPROFILE")]
        [InlineData("DOTNETHOME")]          // not the DOTNET_ family (no underscore)
        [InlineData("MYCORECLR_X")]         // not a prefix match
        public void OrdinaryVariablesAreLeftAlone(string name) =>
            Assert.False(Launcher.IsRuntimeLoaderVariable(name));
    }
}
