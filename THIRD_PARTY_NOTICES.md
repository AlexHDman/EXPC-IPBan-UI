# Third-party notices

EXPC IPBan UI is an independent Windows graphical interface developed by
AlexHDman / EXPC. It is not affiliated with or endorsed by Digital Ruby, LLC.
The proprietary EXPC license applies only to original EXPC code. It does not
relicense third-party software or grant reuse rights to EXPC branding.

## Digital Ruby IPBan

- Project: [DigitalRuby/IPBan](https://github.com/DigitalRuby/IPBan).
- Copyright (c) 2012-present Digital Ruby, LLC - https://ipban.com.
- License: MIT. The original notice is preserved in
  [licenses/DigitalRuby-IPBan-MIT.txt](licenses/DigitalRuby-IPBan-MIT.txt).
- IPBan is a separately installed service. This repository does not bundle its
  executable, configuration, runtime database or the unofficial laboratory build.
- The Manager currently downloads the official upstream installation script on
  explicit install/recovery actions. That script is not EXPC code; its upstream
  MIT terms remain applicable. No upstream installer was executed by this audit.

## Application / runtime dependencies

| Component | Version inspected | License | Role |
|---|---|---|---|
| Microsoft.NETCore.App / Microsoft.WindowsDesktop.App | 10.0.16 (Development Preview); 10.0.12 (preserved v0.6.7) | MIT plus included third-party notices | self-contained .NET / WPF runtime |
| System.Management | 10.0.0 | MIT | Windows management queries |
| System.Diagnostics.EventLog | 10.0.0 | MIT | Windows event log access |
| System.ServiceProcess.ServiceController | 10.0.0 | MIT | Windows service management |
| System.CodeDom | 10.0.0 | MIT | transitive dependency |
| Microsoft.NET.ILLink.Tasks | 10.0.16 | MIT plus included third-party notices | build tooling; trimming disabled |

Original runtime/package notices are under [licenses](licenses/). Resolved versions
must be checked again when producing a new binary; a cache's newest runtime is not
proof that a particular executable includes it. Existing v0.6.7 notices remain
beside its preserved Portable. This audit does not change that distribution.

## Test / development dependencies

| Component | Version inspected | License |
|---|---|---|
| Microsoft.NET.Test.Sdk / Microsoft.CodeCoverage | 17.14.1 | MIT |
| Microsoft.TestPlatform.ObjectModel / Microsoft.TestPlatform.TestHost | 17.14.1 | MIT |
| Newtonsoft.Json | 13.0.3 | MIT |
| xunit / assert / core / extensibility packages | 2.9.3 | Apache-2.0 |
| xunit.analyzers | 1.18.0 | Apache-2.0 |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 |
| xunit.abstractions | 2.0.3 | upstream xUnit license; legacy package uses a license URL |

NuGet package license expressions were inspected locally. The legacy abstractions
package does not embed a license expression/text: its historical license URL must
be verified before redistributing that DLL. Test binaries and NuGet packages are
not part of the proposed source publication or application distribution.

The [xUnit license](https://github.com/xunit/xunit/blob/v2-2.9.3/license.txt) includes
Apache-2.0 terms and separate MIT attribution for imported .NET code. Original
notices are preserved without applying the EXPC license to those components.

Windows system libraries and installed Segoe fonts are provided by Windows; their
font files and Windows DLLs are not copied into this source repository. Inno Setup
is an external installer compiler; its executable is not redistributed here.

## Scope

The official IPBan source laboratory has its own dependencies (including SQLite)
and is excluded from publication. Its notices are not a substitute for the above
Manager dependency review. No blanket claim that all third-party material is
covered by the proprietary EXPC license is made.
