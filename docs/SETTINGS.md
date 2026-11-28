# Settings and persistence

Settings live in `%LOCALAPPDATA%\Deskbar\settings.json`, UTF-8 encoded and versioned with `schemaVersion`. Writes use a temporary file followed by replacement. Unsupported versions and invalid values are reported rather than silently reset.

Reads and writes by all `SettingsStore` instances in the same process are serialized. Each save validates and copies its input before waiting, so later mutations do not change that queued write. Callers must not mutate the input concurrently while that copy is being made. In the Dock, settings, widgets and pinned-app edits are additionally serialized: each candidate is saved before replacing the corresponding in-memory section, so a failed edit cannot leak into a later save. Dock and widget dialogs reject a save if their section has changed since they opened; reopen the dialog and review the changes. Errors wait until an open Deskbar dialog closes. Interactive conflict and error-dialog behavior remains unverified. Closing the Dock cancels edits still waiting to save; a save already being committed can still finish. Each write creates a uniquely named temporary file in the settings directory and replaces the target after flushing; errors are reported. Failed or canceled writes attempt to remove their own temporary file, and report cleanup failures together with the original error. A forced termination or crash may leave an orphaned `settings.json.<id>.tmp` file; it is not automatically removed. Separate processes are not serialized, and competing writes can fail or overwrite each other. Empty or malformed JSON is reported as an invalid settings file and is not replaced automatically.

Current keys:

| Key | Default | Description |
|---|---|---|
| `schemaVersion` | `2` | Settings data schema; version 1 loads as version 2 and is saved on the next settings write |
| `dock.edge` | `bottom` | `top` or `bottom` |
| `dock.monitorDeviceName` | `null` | Windows display device name; `null` selects the primary display |
| `dock.size` | `medium` | `small`, `medium` or `large` |
| `dock.theme` | `midnight` | `system`, `black`, `white`, `liquid-glass`, `ios-glass` or `midnight`; rendered over the Windows Mica system backdrop |
| `dock.trayEnabled` | `true` | Create the native notification-area icon at startup |
| `dock.hotkeyEnabled` | `true` | Register `Win+Shift+I` at startup |
| `pinnedApps` | `[]` | User-selected app names and paths in Dock display order |
| `enabledWidgets` | `clock`, `cpu`, `memory`, `media` | IDs of selected dock widgets in display order; unknown IDs are retained when editing |
| `calDavAccounts` | `[]` | Account metadata: unique nonempty `id` (GUID), `name` and HTTPS `collectionUrl`; maximum 20 accounts |

Dock edge, monitor, size, theme, tray icon and Win+Shift+I activation are editable through the Settings dialog. Monitor selection applies to both the Dock and Island without changing the Island's expanded state. Tray and hotkey choices take effect after restarting Deskbar. Widgets are toggled and reordered with the Dock's **Widgets** picker. Drag a grip to the target row, or select a row and use the up/down buttons; changes take effect only after saving.

Right-click a pinned app to move it left or right, or remove it from the Dock. The updated order is saved in `pinnedApps`; this does not move or delete the underlying files. Add, remove and reorder operations are serialized within the Dock. Closing the Dock cancels waiting operations and ignores picker or confirmation results that arrive afterwards. A save already being committed can still finish.

The optional `battery` widget is available in the picker but is not enabled by default. It reports no battery or unknown readings explicitly. Island battery peeks are independent of this widget: after an initial baseline, charging changes, low/critical status and downward crossings of 20%, 10% or 5% show a brief notice. The latest battery notice waits behind a timer notice and is deferred during fullscreen. Actual battery and charger changes remain unverified.

The optional `network` widget is also disabled by default. It reports the Windows connectivity assessment, not a guarantee that a particular service is reachable. Island Stats displays the same status regardless of the widget selection.

The optional **Deskbar bei der Anmeldung starten** setting is stored by Windows rather than in JSON and is not part of the JSON save transaction. Unpackaged builds register the current `Deskbar.exe` in the current user's `Software\Microsoft\Windows\CurrentVersion\Run` key as `MKaiser110.Deskbar`. The checkbox reflects registration, not whether Windows Startup settings or policies subsequently block it. Moving the executable requires enabling startup again from the new location; enabling from a different installation explicitly replaces the existing Deskbar entry. MSIX uses the `DeskbarStartup` startup task, initially disabled; Windows can prevent or override its activation. Signed MSIX installation and startup remain untested.

Version 1 settings without `calDavAccounts` load with an empty list; the original file is not changed until the next successful save. Older Deskbar builds reject version 2 instead of silently discarding account metadata. Account names are limited to 128 characters and collection URLs to 2048; URLs with user info, queries or fragments are rejected. The collection URL and account name are stored as plaintext metadata, so do not put secrets in their path or name. Passwords and access tokens must never be written to this JSON file.

The Dock context menu's **CalDAV-Konten...** dialog can add or remove accounts using a known collection URL. Passwords are stored as generic Windows Credential Manager entries scoped to account and HTTPS origin. Selecting an account and choosing **Verbindung testen** sends an authenticated, read-only query for the current month. The response may contain event data, which is checked in memory but not interpreted, displayed or cached. Closing the dialog cancels the request; an in-progress Windows credential lookup itself cannot be interrupted. Adding an account alone does not connect. Changing a password or URL currently requires removing and re-adding the account. Removal does not affect the server. Account UI, real Credential Manager writes and provider compatibility remain unverified.

The two stores cannot be updated atomically. Adding saves the credential first and deletes it if saving settings fails; a failed rollback is reported with the account ID so its `MKaiser110.Deskbar.CalDAV.<id>.<origin-hash>` entry can be found in Windows Credential Manager. Removing deletes the credential first; if settings fail, the account remains listed without credentials and removal can be retried. Cancellation does not interrupt an operation after its credential step begins, but shutdown or termination can still stop the process between steps and leave an orphan credential or an account without credentials. Queued operations are canceled.
