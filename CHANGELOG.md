# Changelog

## [4.4] - 2026-12-14
- Improved: Overall performance increased
- Fixed: GDI and cache issues

## [4.3] - 2026-12-02
- New: Completely redesigned the browser import form.
- New: Enable DPI scaling module in options.
- Improved: Visual polishing.

## [4.2] - 2026-12-01
- Improved: Performance when vault contains thousands of accounts.
- Improved: UI polishing

## [4.1] - 2026-12-01
- New: read-only integrity verification for the active vault and retained encrypted backups.
- New: browser-export CSV import for Firefox, Chrome and Edge, with duplicate detection and encryption before vault insertion.
- New: Hardened automatic locking with system-idle detection, Windows session-lock/suspend handling and an optional lock-on-minimize setting.
- New: UI layouts re-designed for better usability.

## [4.0] — 2026-11-24
- New: Major visual overhaul
- New: Introduced AES-256-GCM encryption and HMAC-SHA-256 integrity protection.
- New: Versioned cryptographic identifiers, bounded KDF parameters, and Windows CNG support 
- New: Enforce password strength during creation, changes, and relevant security-mode changes.
- New: HaveIBeenPwned integration and better security report
- New: FIDO2 / WebAuthn support with ES256/P-256 with required user verification.

## [3.3] - 2023-10-09

- New: Advanced password generator options.
- Improved: Overall performance.

## [3.2] - 2023-01-08

- New: Lain properly supports DPI scaling.
- Security: Newtonsoft.Json updated.

## [3.1] - 2022-02-21

- Hotfix: Changed some shortcuts to avoid conflicts.

## [3.0] - 2022-02-07

- New: Shortcuts support for basic functionality.
- Improved: Enhanced security for password strings.

## [2.9] - 2022-02-02

- New: Custom salt override support for legacy profiles.
- New: Auto-size columns option.
- Improved: Better visuals and easier-to-read interface.
- Minor bug fixes.

## [2.8] - 2021-06-12

- New: Analyze accounts to find identical passwords.
- New: Colorized UI.

## [2.7] - 2021-06-11

- New: Choose random password length.
- New: Optional link associated with an account.
- New: Minimal decoration with icons.

## [2.6] - 2021-05-03

- Removed: Backup & Restore feature.
- Removed: Reset button when locked.

## [2.5] - 2019-11-21

- Bugfix when restoring state.

## [2.4] - 2019-11-15

- New: Choose font size.
- New: Hide passwords from list.
- New: Keep window size and position.
- Improved: More complex random passwords.
- Improved: Search by title and account.

## [2.3] - 2019-11-14

- New: Total UI redesign.
- Fixed: UI-related bugs.
- Improved: Update flow.

## [2.2] - 2018-07-14

- Hotfix: Delete all and Options button anchoring.

## [2.1] - 2018-07-13

- Clear clipboard when exiting.
- Added confirmation prompts for deleting accounts when authorization is disabled.
- Removed Note and Reset buttons from the main window.

## [2.0] - 2018-02-21

- Larger scaling and fonts.
- New: Check for newer version.
- Fixed: Enter key behavior in the note field.

## [1.9] - 2017-10-26

- Minor bug fixes and general improvements.
- UI changes.

## [1.8] - 2017-04-03

- Minor bug fixes.

## [1.7] - 2017-02-17

- Added random password generator.

## [1.6] - 2017-02-03

- Cosmetic changes.

## [1.5] - 2016-12-14

- Addressed various issues.

## [1.4] - 2016-12-12

- Added backup/restore profile and accounts.

## [1.3] - 2016-12-05

- Minor bug fixes.

## [1.2] - 2016-11-27

- Major bug fixes.

## [1.1] - 2016-11-25

- Added automatic lock option.
- Added start with Windows option.
- Security improvements.

## [1.0] - 2016-11-24

- Initial release.
