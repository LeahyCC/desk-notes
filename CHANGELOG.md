# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Changed

- The tray tooltip shows the version.
- Starting a different DeskNotes exe quits the one that is running and starts the new one.

### Fixed

- New note from a note's menu keeps that note's glass level.
- After hiding every note and making a new one, show/hide hides again instead of showing them all.
- Deleting that new note, the next show/hide brings the hidden notes back.
- A note that cannot be saved is written to `error.log`, once when it starts failing and once when it saves again.
- Moving or resizing a note no longer writes over text added to its file in another editor. The note on screen shows the new text, and if both sides changed it, the other version is kept in the trash folder.
- Start with Windows removes a path that is not this exe, so login does not start an old copy.

## [0.2.0] - 2026-10-27

### Added

- MIT license, contributing guide, code of conduct and security policy.
- CI build and a release workflow that publishes both exes.
- Screenshots in the README.
- An app icon, on the exe and in the tray.
- Ctrl+Alt+N makes a new note at the mouse, and Ctrl+Alt+H shows or hides every note.
- Glass level per note: Clear, Glass, Frosted or Solid.
- Lock position, so a note cannot be dragged or resized.
- A note saved on a monitor that is gone comes back on the main one, stepped apart from any others.
- Crashes are written to `%APPDATA%\DeskNotes\error.log`.

### Changed

- Starting DeskNotes while it is already running shows the notes.

### Fixed

- Note loss and startup bugs found in review.
- Click-through applies as soon as it is turned on.
- Start with Windows turns off when the exe has moved.
- A note file that cannot be read is logged, and the other notes still open.

## [0.1.0] - 2026-10-26

### Added

- Sticky notes with five layers: Stay topmost, Topmost, Normal, Bottom and On desktop.
- Click-through with a live strip at the top.
- Notes saved as markdown with frontmatter in `%APPDATA%\DeskNotes\notes\`.
- Tray icon with new note, show or hide all, start with Windows, open folder and quit.

[Unreleased]: https://github.com/LeahyCC/desk-notes/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/LeahyCC/desk-notes/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/LeahyCC/desk-notes/releases/tag/v0.1.0
