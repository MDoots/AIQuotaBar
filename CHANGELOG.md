# Changelog

All notable changes to **AIQuotaBar** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [1.4.2]

* Give the optional Support AIQuotaBar button bright logo-blue lettering and icon on a dark centre with a gold outline in both themes.

## [1.4.1]

* Added a free quota overview with remaining allowance, reported reset and a distinct last successful reading and last check.
* Kept the corrected work-session tracker and tucked it behind an optional section. Gaps and resets are explicit.
* Added an optional browser-based support link in the overview, widget menu and tray. No purchases or paid features in the app.
* Kept numeric tray icons, provider refresh diagnostics, desktop window controls and local-only settings.

## [1.0.5] - 2026-10-02

### Fixed

* Restore live Codex quota polling with a process-local plugins feature override and official effective-configuration verification, suppressing helper marketplace startup without changing normal Codex plugin settings.
* Contain a selected helper whose safe configuration cannot be verified, while preserving last-known-good quota through genuine transient failures.

* Clearly label compatibility-paused quota as stale and exclude it from the tray's lowest-quota summary.

The earlier paused candidate was containment only and was never accepted as this functional release. Its [record](docs/codex-1.0.5-containment-record.md) and artifacts remain preserved.

## [1.0.4] - 2026-09-19

### Fixed

* Show rescan progress and completion in Settings even when provider results are unchanged.
* Use Codex app-server's documented default stdio transport without a version-specific flag.
* Explicitly declare per-monitor DPI awareness in the executable manifest.
* Preserve distinct Codex quota pools and unknown percentages.
* Show a clear authentication message when signed-out Codex reports an invalid-request error.
* Bound provider output, cancellation and owned-process cleanup; sanitize RPC errors and avoid interactive Claude usage queries.
* Clear cached quotas after an observed account change while preserving last-known-good data through transient failures.
* Size docked bars to visible content and retain a reachable actions menu at the 170-DIP floating minimum.

### Changed

* Validation probes now exercise production adapters and report unavailable or unsupported quota truthfully.
* Portable builds support isolated candidate directories. Release documentation distinguishes automated checks from pending Windows and Store acceptance.

## [1.0.1] - 2026-09-01

### Changed

* **Provider CLI Setup Guidance:** Hardened provider onboarding wording across Settings cards to explicitly require official command-line interfaces (`agy`, `codex`, `claude`, `grok`, and `copilot`).
* **Corrected Antigravity Installation Link:** Updated Google Antigravity setup URL from generic desktop app download to the official CLI installation and authentication page (`https://antigravity.google/docs/cli/install/`).
* **Direct GitHub Copilot Installation Link:** Updated GitHub Copilot setup URL directly to the official CLI installation guide (`https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/install-copilot-cli`).
* **Store Certification Onboarding:** Refined clean-machine onboarding copy to clarify local CLI prerequisites for Microsoft certification reviewers.

---

## [1.0.0] - 2026-08-29

### Added

* **Five-Provider Monitoring:** Integrated official local support for Claude Code, Grok Build, and GitHub Copilot alongside OpenAI Codex and Google Antigravity.
* **Adaptive & Resizable Floating Widget:** Responsive horizontal resizing (170px to 580px) with adaptive label typography and truncation across Expanded and Compact layout modes.
* **Soft Docked Mode:** Screen-edge magnetic docking (Top or Bottom) with optional auto-hide on mouse leave and customizable horizontal anchoring.
* **Provider & Row Visibility Controls:** Customize which providers and individual quota windows appear in the widget and system tray.
* **Quota-Aware System Tray Health:** Color-coded tray icon reflecting overall quota health, lowest remaining capacity, and quick-status context menu summaries.
* **Low & Exhausted Quota Notifications:** Configurable Windows desktop notifications when quota drops below warning or exhaustion thresholds, with automatic baseline re-arming.
* **Provider Discovery & Onboarding:** Automatic local executable discovery and guided onboarding status in Settings with one-click refresh.
* **Windows Sleep/Resume Recovery:** Coordinated background refresh recovery after PC wake with native power event handling.
* **Consolidated Window Restoration:** Centralized and hardened "Open AIQuotaBar" restore path with automatic off-screen coordinate recovery.
* **Live Provider Test Harness:** Non-destructive live verification script (`scripts/test-live-providers.ps1`) protecting active developer sessions.

### Changed

* **Plan-Agnostic Quota Semantics:** Support displaying legitimate finite quotas across all account tiers (Free, trial, paid, promotional, or enterprise).
* **Last-Known-Good Quota Resilience:** Retain and visually flag last successful quota rows during transient network/process timeouts or errors without clearing data.
* **Fail-Closed Provider Protocols:** Strict non-interactive authentication validation and schema verification across all provider runners.
* **Control-Flow Cancellation Safety:** Cancelled refresh attempts preserve valid existing quota without marking rows stale or generating false alerts.
* **Centralized Provider Catalog:** Unified provider descriptors, CLI locators, metadata, and brand styling in `ProviderCatalog`.
* **Dynamic Work-Area Sizing:** Viewport-aware vertical constraint handling and first-run centring across multi-monitor setups.

---

## [0.2.0] - 2026-08-27

Initial public release of AIQuotaBar, introducing local-first multi-provider quota tracking for OpenAI Codex and Google Antigravity.

### Added

* **OpenAI Codex Provider:** Live subscription quota and rate-limit tracking via local JSON-RPC over stdio with the official `codex app-server`.
* **Google Antigravity Provider:** Quota monitoring via local process execution of the official `agy` CLI (`agy -p "/usage" --output-format json`).
* **Multi-Provider WPF Widget:** Windows 11 desktop widget supporting simultaneous monitoring of multiple AI subscription quotas with per-provider section isolation.
* **Semantic Quota Progress Visualization:** Color-coded remaining quota bars (Teal/Green for healthy, Amber for warning under 20%, Red for nearly exhausted under 5%) with reset-time indicators.
* **Compact & Expanded Modes:** Toggle between full multi-window quota details and a minimal single-line status bar.
* **Always on Top:** Pin widget above active editor and coding workspace windows.
* **System Tray Integration:** Minimize to Windows system tray (`NotifyIcon`) with interactive context menu, show/hide toggle, and exit commands.
* **Settings Persistence:** Automatic persistence of window coordinates, display mode, and always-on-top state in `%LOCALAPPDATA%\AIQuotaBar\settings.json`.
* **Start with Windows:** Optional startup registration via Windows Registry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
* **Self-Contained Portable Build:** Single-file Windows x64 executable requiring no pre-installed .NET runtime.
* **Local-First & Zero-Telemetry Architecture:** Provider-owned authentication with zero telemetry, zero analytics, zero cloud backend, and zero third-party production dependencies.
