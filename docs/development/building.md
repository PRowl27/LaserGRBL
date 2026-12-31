# Build and development environment

**Status:** verified 2026-12-30 on macOS 27.2 (26B123), Apple Silicon, .NET SDK 11.0.101. Every command
below was run on that machine. Linux and Windows have not been tried.

## Environment

| Tool | Version | Needed for |
|---|---|---|
| .NET SDK (Homebrew) | 11.0.101, runtime 11.0.1 | Building and testing the port |
| Mono (Homebrew) | 6.14.1 | Only for the upstream baseline build below |

`libusb` 1.0.30, `potrace` 1.16 and `libart` 2.3.21 are also installed through Homebrew. Nothing in the
source uses them (see `docs/planning/PORTING_AUDIT.md` §3), and no other installed package depends on
them.

## Canonical commands

Run from the repository root.

```bash
# Build everything in the port
dotnet build lasergrbl-native/lasergrbl-native.slnx

# Run all tests
dotnet test lasergrbl-native/lasergrbl-native.slnx

# List tests without running them
dotnet test lasergrbl-native/tests/Core.Tests/Core.Tests.csproj --list-tests

# Show SDK and runtime information
dotnet --info
```

Last result: build succeeded for all six projects with 0 warnings and 0 errors; 1 test passed, 0 failed.

**Exit codes are reliable.** `dotnet build` returns 1 when a build fails. Piping it (for example into
`tail`) returns the exit code of the last command in the pipe instead, so run `set -o pipefail` first or do
not pipe.

New projects must be added to the solution, otherwise the commands above skip them silently:

```bash
dotnet sln lasergrbl-native/lasergrbl-native.slnx add --in-root <path to .csproj>
```

## Upstream baseline build

### As published: fails

```
$ dotnet build LaserGRBL/LaserGRBL.csproj -v minimal
... error MSB3644: The reference assemblies for .NETFramework,Version=v4.0 were not found. ...
Build FAILED.
```

The .NET SDK does not ship .NET Framework 4.0 reference assemblies.

### With Mono's reference assemblies: compiles

All 751 upstream C# files compile unmodified when the build uses the reference assemblies that ship with
Mono. This gives us the original parser to compare against (see
`docs/planning/phases/02b-gcode-parsing.md`). The build works on a copy, so `LaserGRBL/` is not touched.

```bash
ORACLE=$(mktemp -d)
rsync -a --exclude obj --exclude bin LaserGRBL/ "$ORACLE/LaserGRBL/"

cat > "$ORACLE/shim.cs" <<'EOF'
namespace System.Diagnostics.Eventing.Reader { internal static class Shim { } }
EOF

cat > "$ORACLE/oracle.targets" <<'EOF'
<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <ItemGroup>
    <Compile Include="$(MSBuildThisFileDirectory)shim.cs" />
  </ItemGroup>
  <Target Name="StripResx" BeforeTargets="SplitResourcesByCulture;AssignTargetPaths">
    <ItemGroup>
      <EmbeddedResource Remove="@(EmbeddedResource)" Condition="'%(Extension)' == '.resx'" />
    </ItemGroup>
  </Target>
</Project>
EOF

dotnet build "$ORACLE/LaserGRBL/LaserGRBL.csproj" -nologo -p:Configuration=Release \
  -p:FrameworkPathOverride="$(brew --prefix mono)/lib/mono/4.0-api" \
  -p:CustomBeforeMicrosoftCommonTargets="$ORACLE/oracle.targets" \
  -p:RunPostBuildEvent=Never

ls -l "$ORACLE/LaserGRBL/bin/Release/LaserGRBL.exe"
```

The two extra files work around gaps in the environment, not in the source:

- `shim.cs`: `PreviewForm.cs` has an unused `using System.Diagnostics.Eventing.Reader;` and Mono does not
  provide that namespace.
- `oracle.targets`: form resources contain images that need `libgdiplus` to process, which is not
  installed. The CSV resources are kept.

**This is a library to test against, not a working application.** Its windows cannot open because their
resources are missing. When calling it from a test driver under Mono:

- Redirect `HOME` and `XDG_CONFIG_HOME` to a temporary directory. `Settings` creates a `LaserGRBL` folder
  in the user's configuration directory.
- `GrblFile.LoadFile` does not work outside Windows, because it times itself with `Tools.HiResTimer`, which
  calls `Kernel32.dll`. Fill `GrblFile.Commands` directly and invoke the private `Analyze()` by reflection.
- Do not open a COM wrapper from it.

## Framework policy

`net11.0` is the accepted target framework. Avalonia 12.2.2 is still a proposal. The evidence is in
`docs/architecture/overview.md`.
