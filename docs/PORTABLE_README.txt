EXPC IPBan Manager 0.6.3 — PRIVATE BUILD-ONLY CANDIDATE / Windows 11 x64

Final portable: dist\Portable\EXPC-IPBan-Manager-v0.6.3-Portable.exe.
Administrator elevation is requested by the executable manifest.
The .NET 10 Windows Desktop runtime is bundled; no runtime installation is required.
No CMD launcher is used. A separate Manager-only Setup is available.

First run: Check / 6-24-30 Protection -> Trusted Lists -> apply 6-24-30 -> Check.
Use Install only for an absent installation. Use Update / Recovery for partial/broken states.
IPBan Service / Settings groups service and UI settings. Startup is always maximized.
READY means healthy configuration without current blocking evidence; PROTECTED
also requires current enabled IPBan blocking coverage. Attention opens the relevant
page or an inline problem list. Incomplete metrics are never presented as zero.
Recovery completion and protection health are separate results. Successful reinstall
is not an operation error just because required Firewall blocks are missing.
Show differences displays runtime-only missing addresses; no list is exported.
PNG protection cards contain aggregate metrics only, not addresses or raw logs.
Real IPs must be entered at runtime. There are no built-in trusted addresses.
The GUI displays actual runtime IPs. Normal results and confirmations remain inline.
Startup shows localized Starting text until diagnostics complete.
If the initial probe fails, final-state actions remain blocked with an inline retry.
Whitelist target selector: personal preset or operational config. Apply my list merges
the captured preset with all existing operational entries; it does not replace them.

Backups: C:\ProgramData\EXPC\IPBanManager\Backups
Logs: C:\ProgramData\EXPC\IPBanManager\Logs
Operational Whitelist: C:\Program Files\IPBan\ipban.config
Private preset: C:\ProgramData\EXPC\IPBanManager\trusted-ips.local.json
UI preferences/geometry: LocalAppData\EXPC\IPBanManager (current administrator).
Compatible old UI settings are copied once; shared originals remain intact.

Force Recovery requires explicit inline danger confirmation and retains the old directory.
No destructive recovery has been tested on this workstation. Validate in a disposable
Windows 11 VM with a separate recovery access channel before production use.

For a read-only smoke run: EXPC.IPBanManager.exe --smoke-readonly --exit-after-smoke
This mode probes the host read-only, then renders actual WPF controls with labelled
documentation-only fixtures. It does NOT capture live addresses or exercise production
mutations. Logs and render evidence are written to the sibling verification directory.
Normal startup logs always use ProgramData. Do not share screenshots of real runtime IPs.

Open full log opens the non-modal dark viewer with separate application/IPBan tabs.
Copy and Save As use the filtered selection; Clear View never modifies source logs.
Missing native IPBan logs display unavailable. Raw mode preserves original text.

artifacts is staging only. Final distribution and checksums are under dist.
When launched from dist, smoke evidence is kept under artifacts\verification.
Installer installs only EXPC Manager. Manager uninstall preserves ProgramData and IPBan.
Run Setup as administrator: Manager installs only into that administrator's profile,
with HKCU registration and personal shortcuts. Verified known v0.5.x all-users
Manager packages are migrated; unknown/noncanonical packages are rejected.
Installer execution, migration, reboot and real attack tests for this version:
NOT VERIFIED. Follow docs\V0.6.3_VISUAL_REFACTOR.md before production use.

The selected build uses single-file compression, no trimming and no ReadyToRun.
Build-Portable.ps1 -Uncompressed reproduces the larger comparison variant.

This portable build is unsigned. UAC publisher verification is not available.
Third-party license notices are in LICENSES.
