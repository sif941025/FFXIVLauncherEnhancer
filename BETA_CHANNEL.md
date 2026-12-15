# Beta testing channel

The `beta` branch is the pre-release channel for FFXIV Launcher Enhancer.

Every push to this branch builds a separate Windows Beta installer and publishes a GitHub prerelease tagged `beta-<version>`. The Beta app has its own installation directory, settings, OTP credentials, update cache, and Enhancer-managed Dalamud profile storage.

To update an installed Beta build, open **FFXIV Launcher Enhancer Beta** and click **更新測試版**. The app checks the newest Beta prerelease, verifies the installer SHA-256 digest, and installs it without replacing the Stable app.

Stable releases continue to use `main` and `v*` tags.
