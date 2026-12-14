# Privacy Policy for AIQuotaBar

**Last updated:** December 2026

**Publisher:** AGIFutures  
**Contact:** marc@agifutures.io  

---

## 1. Overview

AIQuotaBar is a lightweight, local-first Windows desktop widget designed to monitor AI subscription quotas and rate limits across developer tools installed on your computer.

Your privacy and security are fundamental principles of our design.

---

## 2. No Telemetry, Analytics, or Backend

* **Zero Telemetry:** AIQuotaBar contains no analytics, diagnostic beacons, crash reporting SDKs, or tracking code.
* **No Advertising:** AIQuotaBar is completely ad-free.
* **No Cloud Backend:** AGIFutures operates no cloud servers, account systems, or remote telemetry endpoints for AIQuotaBar.
* **No AIQuotaBar Account:** You do not need to register, create an account, or log in with AGIFutures to use AIQuotaBar.

---

## 3. Local-First Architecture & Provider Data

* **Local Communication:** AIQuotaBar checks quota information locally by communicating directly with the official command-line tools or desktop processes already installed and authenticated on your machine (such as OpenAI Codex, Google Antigravity, Claude Code, Grok Build, and GitHub Copilot).
* **Provider Authentication:** AIQuotaBar **never** reads, copies, or persists your passwords, API keys, session tokens, or provider credential files. All authentication is managed exclusively by the respective provider tools.
* **Network Egress:** AIQuotaBar itself makes no outbound network connections on its own behalf. Note that provider-owned CLI tools and processes communicate directly with their own service backends in accordance with their respective privacy policies.
* **Optional Claude status line.** When you configure Claude Code’s status line, its hook writes the model display name, quota percentages, reset times and observation time to the AIQuotaBar local data folder. AIQuotaBar checks the official CLI sign-in status and reads this app-owned cache.
* **Work sessions.** The current app keeps the session summary in memory until the next session or app exit. It does not write quota history or a notification activity log. Files written by older builds are not automatically deleted.
* **Optional tip.** If you choose Support AIQuotaBar, the app asks Windows to open the third-party Buy Me a Coffee page in your browser. AIQuotaBar does not collect payment or account details; that site’s own privacy policy covers your visit.
* **Account Changes:** Where official tools expose account metadata, AIQuotaBar compares an in-memory fingerprint to avoid displaying a previous account's cached quota. These fingerprints and temporary account markers are not saved or included in diagnostics.

---

## 4. Local Settings & Storage

* **Local Preferences:** Your widget preferences (such as window position, width, compact mode, dock mode, always-on-top, and per-provider visibility preferences) are stored strictly on your local computer in:
  ```
  %LOCALAPPDATA%\AIQuotaBar\settings.json
  ```
* **Theme and shortcuts.** Settings store the theme, optional global keyboard shortcut, widget preferences and timed mute locally. System theme reads the Windows app colour preference. The shortcut uses Windows hotkey registration and does not record keystrokes.
* **CLI paths and copying.** A CLI path that you choose is stored in local settings and used to start that provider’s tool. Copied diagnostics contain app, operating system and appearance information, plus provider discovery, quota status, latency and window counts. Settings backups omit executable paths, monitor positions, Windows startup and temporary alert state. Copy quota summary puts fixed provider and window labels, percentages, timers and optional pace estimates on the Windows clipboard at your request.
* **Data Removal:** Deleting the `%LOCALAPPDATA%\AIQuotaBar\` directory removes the local settings stored there by AIQuotaBar. Uninstalling the application may leave local settings behind, depending on the distribution route.

---

## 5. Third-Party Services

The packaged edition asks Windows for Microsoft Store pricing and licence status. Microsoft handles purchase and restore through the signed-in Store account. AIQuotaBar also interacts with the provider software you install and authenticate. Your use of third-party AI provider services remains governed by their respective terms of service and privacy policies:

* OpenAI (Codex / ChatGPT)
* Google (Antigravity / Gemini)
* Anthropic (Claude Code)
* xAI (Grok Build)
* GitHub / Microsoft (GitHub Copilot)

---

## 6. Contact

If you have any questions or feedback regarding this Privacy Policy, please contact:

**AGIFutures**  
Email: [marc@agifutures.io](mailto:marc@agifutures.io)  
Website: [https://github.com/MDoots/AIQuotaBar](https://github.com/MDoots/AIQuotaBar)
