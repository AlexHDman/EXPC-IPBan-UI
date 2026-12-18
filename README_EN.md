![EXPC IPBan UI — IP address monitoring and blocking](assets/IPBan-Hacker.webp)

[Русский](README.md) · **English** · [Version history](CHANGELOG.md) · [GitHub Releases](https://github.com/AlexHDman/EXPC-IPBan-UI/releases)

# EXPC IPBan UI

An independent EXPC Windows x64 interface for [Digital Ruby IPBan](https://github.com/DigitalRuby/IPBan). It helps administrators monitor failed sign-ins, diagnose protection and manage trusted and blocked IP addresses.

Digital Ruby IPBan analyzes sign-in events and applies blocking rules. EXPC IPBan UI manages its settings and displays results. The project is developed independently of Digital Ruby.

| UI version | Status |
| --- | --- |
| **0.6.8** | Development Preview, public source on `main` |
| **0.6.9** | Working version deployed across the owner's servers |
| **0.6.10** | Locally verified installer with full uninstall |
| **0.7.0** | Test build, acceptance PARTIAL |

[Detailed version history](CHANGELOG.md)

## What's new

### 0.6.9 — repeated sign-in attempts

- An address appears in repeated attempts after its second recorded failure.
- Review attempts today and across retained history, active days, timestamps, protocol and the Returning marker.
- The dashboard shows daily failures, the latest attempt, active blocks and access to ban history.
- History uses available IPBan logs and local persistence. Successful sign-ins are excluded.

### 0.6.10 — uninstallation

Confirmed Manager uninstallation also removes the verified Digital Ruby IPBan service, associated firewall rules and recognized product files. An upgrade preserves the running service, settings and data.

All eight requested installation, upgrade, uninstall and restart-deletion scenarios passed in Windows Sandbox using IPBan Free 4.1.0.

### 0.7.0 — test build

- Read-only RDP settings, configured port, TCP listener ownership and active Windows Firewall profiles within Protection.
- IPv4/IPv6 unban confirmation based on two consecutive IPBan firewall observations.
- IPv4 /24 and IPv6 /64 subnet analytics with per-address details.
- Bounded asynchronous process output capture, timeouts, cancellation and scoped process-tree management.

**727/727 automated tests passed.** Installation and launch of the exact test package in Windows Sandbox were verified. Light theme, physical DPI and full real-engine unban acceptance, including history after restart, remain pending. Further checks are also required for child-process variants and field RDP configurations.

## 0.7.0 screenshots

Actual offscreen WPF renders of the test build at 1440×940 with synthetic data. Click a thumbnail to open the full image.

| RDP and Firewall diagnostics | Subnets and per-IP details |
| --- | --- |
| [![RDP and Firewall, 0.7.0](assets/screenshots/v070/en-rdp.png)](assets/screenshots/v070/en-rdp.png) | [![Subnets, 0.7.0](assets/screenshots/v070/en-subnets.png)](assets/screenshots/v070/en-subnets.png) |

## Public 0.6.8 preview

| Home | Trusted lists | Update and recovery |
| --- | --- | --- |
| [![Home](assets/screenshots/en-home.png)](assets/screenshots/en-home.png) | [![Trusted lists](assets/screenshots/en-whitelist.png)](assets/screenshots/en-whitelist.png) | [![Update and recovery](assets/screenshots/en-maintenance.png)](assets/screenshots/en-maintenance.png) |

Offscreen WPF with synthetic data. Version 0.6.8 reports service status, the 6-24-30 profile, trusted addresses, Firewall coverage and logs. It supports TXT import/export of the personal list and protection-card export. Stable/Frontier are visible in the UI. Channel switching and rollback are disabled.

## Requirements and availability

- Windows x64 supported by .NET 10, administrator privileges.
- The engine is available separately. [Official IPBan project downloads](https://github.com/DigitalRuby/IPBan/releases). IPBan Free 4.1.0 is the engine version used in 0.6.10 acceptance.
- Build the public 0.6.8 source with the Windows .NET 10 SDK.

EXPC installers for 0.6.9–0.7.0 have only been distributed locally. [GitHub Releases](https://github.com/AlexHDman/EXPC-IPBan-UI/releases) currently has no published binary releases.

From the cloned repository root:

```powershell
dotnet restore EXPC-IPBan.sln --configfile NuGet.Config
dotnet build EXPC-IPBan.sln -c Release --no-restore
dotnet test EXPC-IPBan.sln -c Release --no-build --no-restore
dotnet publish src/EXPC.IPBanManager.App -c Release -r win-x64 --self-contained true
```

Publish produces the public source version's EXE in the publish directory. Launch and engine settings require administrator privileges. Preserve the existing engine configuration and data before changing protection.

## Known limitations

The public 0.6.8 English protection-card export previously showed an intermittent PNG byte mismatch. Its regression test retains strict byte equality. See the version history for the current 0.7.0 test status.

## License

Original EXPC IPBan UI code: Proprietary License — All Rights Reserved. Copyright (c) 2026 AlexHDman / EXPC. Redistribution, modification and commercial use require the copyright holder's written permission, except for rights provided by law and GitHub's terms. [LICENSE](LICENSE)

Third-party components retain their respective licenses, including Digital Ruby IPBan's MIT license. [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)

[EXPC · AlexHDman](https://github.com/AlexHDman) · [Digital Ruby IPBan](https://github.com/DigitalRuby/IPBan)
