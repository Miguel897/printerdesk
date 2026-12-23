# Changelog

All notable changes to PrinterDesk (formerly ScanDesk) are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and versions follow
[Semantic Versioning](https://semver.org/). Each release on GitHub shows its section of this file.
Versions stay below 1.0.0 while the app is still changing quickly; 0.1.0 and 0.2.0 were first
published as 1.0.0 and 1.1.0.

## [Unreleased]

## [0.4.3] - 2026-12-23

### Changed

- PDFium (used to show, print and save PDFs) updated from 160.0.8193 to 161.0.8206.

## [0.4.2] - 2026-12-23

### Changed

- PDFium (used to show and print PDF pages) updated from 160.0.8179 to 160.0.8193.
- Scanner discovery now uses the Windows DNS client (DNS-SD) instead of the Zeroconf library, which
  removes two bundled packages (Zeroconf and System.Reactive). It finds scanners that Zeroconf missed
  on some networks.
- Third-party notices: removed a duplicated copy of the FreeType license.
- **Save PDF** now uses PDFium, which PrinterDesk already bundles, instead of PDFsharp (whose newer
  versions are AGPL-licensed). Saved files look the same: scans stay as the original JPEG data and PDF
  pages are copied as they are. PDFsharp and two of its dependencies are no longer bundled. Saved PDFs
  still name PrinterDesk as their creator, and a save that fails no longer leaves a `.tmp` file behind.

## [0.4.1] - 2026-11-29

### Changed

- PDFium (used to show and print PDF pages) updated from 157.0.8100 to 160.0.8179.

## [0.4.0] - 2026-10-18

### Added

- **Printing** (Print tab, Ctrl+P): print the document on the printer of the same device over the
  network (IPP), no driver needed. Copies, page range, color or black & white, one-sided or two-sided
  (book or flip-up), orientation (landscape pages are turned to fit), paper size and quality.
- Printer status and ink levels in the Print tab; print progress, paper or jam problems, and Cancel.
- **Print preview**: on the Print tab the preview shows each page as it will print: on the chosen paper,
  with the printer's margins, turned to fit (Auto orientation) and in gray for black & white.
- **Open PDF, JPEG and PNG files** (Open…, Ctrl+O, or drop files on the window): their pages are added to
  the document, can be reordered, rotated, printed and saved. PDF pages stay sharp (vector) in saved PDFs.

### Changed

- The preview is drawn by PrinterDesk itself instead of the Edge PDF viewer: it follows the selected page
  right away, has a Fit width mode for checking details, and the Microsoft Edge WebView2 Runtime is no
  longer needed. Its old browser profile folder is deleted on first start.
- Icon-only buttons (move, rotate, delete, search) have names for screen readers.

## [0.3.0] - 2026-10-18

### Changed

- Renamed from ScanDesk to **PrinterDesk**, ahead of adding printing. The exe is now `PrinterDesk.exe`;
  settings and unsaved pages from ScanDesk are moved over on first start.

## [0.2.0] - 2026-10-17

### Added

- App icon for the exe, title bar and taskbar.
- About dialog (ⓘ button, top right): version, privacy statement, links and third-party notices.
- Log file in `%LOCALAPPDATA%\ScanDesk\logs` (kept 7 days) to help diagnose problems.
- The window remembers its size and position, and always opens fully on screen.

### Changed

- Settings are saved safely: a crash while saving no longer leaves a broken settings file.

### Security

- Updated the bundled `System.Security.Cryptography.Pkcs` library to 10.0.13
  (GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7).

## [0.1.0] - 2026-10-12

First release.

### Added

- Scan from eSCL (AirScan / Mopria) network scanners, found automatically or by IP address.
- Flatbed and document feeder; manual two-sided scanning for feeders without duplex.
- Live PDF preview, page thumbnails, reorder by drag and drop, rotate and delete pages.
- Save as PDF (scanner JPEGs embedded without recompression) or as JPEG files.
- Unsaved pages survive a crash or close and are offered on the next start.
