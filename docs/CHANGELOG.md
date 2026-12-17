# Documentation and Workflow Changelog

## 2026-12-17 — Standalone Font Manager (Draft PR #28; unreleased)
- Add a separate Font Manager UI and safe import/list/enable/disable/delete workflow for FontChanger-generated TTMP2 font packs.
- Add on-demand download of the official standalone FontChanger generator with SHA-256 verification.
- Store Enhancer-owned font packs in XivAlexander's user-level TexToolsMods directory, disabled by default.
- Require the existing XivAlexander Modding runtime for in-game overlays; do not inject its DLL or modify game data.
- Keep Stable v1.1.0 unchanged. The feature remains a development preview pending Windows manual validation.
- Windows CI run #498 passed: 80 automated checks, Windows x64 publish, installer packaging and four artifact uploads succeeded.


## 2026-12-16 — FFXIV Launcher Enhancer v1.1.0 (Stable)
- Promote the tested Beta 1.1.0 feature set to Stable.
- Add Google Authenticator migration QR import, including local QR image decoding, multi-image batch handling, and clipboard image paste.
- Improve the OTP account dialog with resizing and whole-dialog scrolling.
- Preserve Windows Credential Manager storage for OTP secrets and the isolated Stable/Beta data and rollback flow.

## 2026-12-16
- Added AI-readable project context, architecture notes, development workflow, roadmap and durable handoff.
- Captured security invariants and current reported UX follow-ups for future sessions.
