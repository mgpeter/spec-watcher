# Changelog

Release notes for spec-watcher. GitHub's generated notes list the commits; this file records what
changes for people and tools that read spec-watcher's output.

## 2.0.0

Reads the status enum that ue-specs 2.0 writes to spec.md's YAML frontmatter.

### Breaking: JSON status values and summary fields

`--format json` now emits `schemaVersion: 2`.

- `specs[].status` is one of `planning`, `ready`, `in-progress`, `testing`, `done`, `on-hold`,
  `superseded` or `unknown`. `complete` is gone: those specs now report `done`.
- `summary` has one count per value: `planning`, `ready`, `inProgress`, `testing`, `done`,
  `onHold`, `superseded`, `unknown`. The `complete` count is gone.
- `specs[].statusRaw` holds the frontmatter `status_note` for a spec with a frontmatter status (or
  the raw value when it is not one of the seven). Legacy specs still report their `> Status:` text.
- `gate.failOn` and the `status` violation `detail` use the same values.
- `version` now reports the actual spec-watcher version (it was fixed at `1.0.0`).

Consumers that matched `"complete"` should match `"done"`, and can branch on `schemaVersion`.

### Changed

- The status comes from the `status:` key in spec.md's frontmatter. Specs without one fall back to
  the legacy `> Status:` line, read with the same head table as `spec-status.sh migrate`.
- The board, detail footer and `--format md` show the seven statuses; Markdown uses the kebab
  values and adds the status note in brackets.
- Drift flags: Testing or Done with a box unticked, Planning or Ready with a box ticked, or In
  progress with every box ticked. On hold and Superseded specs are never flagged.
- The status picker offers the seven values for a spec with a frontmatter status and writes
  `status`, `status_updated` and the lifecycle dates, clearing `status_note`. Legacy specs keep
  the old picker.
- `--fail-on` accepts the seven values and `unknown`; `complete` still works as an alias for `done`.
- The "every box ticked reads as complete" inference applies only to legacy specs.
