# Immutable installed releases

Once a version has been built/released and used for installation, every subsequent code, UI, asset, packaging or behavior change requires a new version number. Never rebuild or replace released binaries under their original version.

- v0.6.5 is released and installed on production servers (operator confirmation, 2026-10-06). Its existing packages are immutable.
- v0.6.6 is released and immutable. Existing packages must remain byte-for-byte unchanged.
- v0.6.7 is a distributed build-only release candidate after completion of Parts 1, 2 and 3. Its verified packages are now immutable; installation and user acceptance remain unverified/pending. Any further binary/UI/package changes require a new version.
- Authorized development target: v0.6.8 Part 1. Development builds/tests only; do not update dist, execute installers or activate Frontier on the host.
- Update Directory.Build.props and app.manifest BEFORE building changed code.
- Check docs/RELEASED_VERSIONS.json, dist and artifacts/previous-dist. Build-Portable.ps1 and Build-Installer.ps1 fail closed for versions already present there.
- Keep old distributions byte-for-byte in artifacts/previous-dist. Never regenerate their README/checksums or installers.
- After verification, stage a new version into dist and register it in RELEASED_VERSIONS.json. Registration conservatively freezes a distributed candidate even before installation is confirmed.
- Rebuilding an unshipped staging candidate is allowed; installation and distribution are separate authorization gates. Never execute an installer merely to verify packaging.

The same rule applies to direct build/publish commands; bypassing the scripted guard is not permission to reuse a released version.
