# Settings and persistence

Settings live in `%LOCALAPPDATA%\Deskbar\settings.json`, UTF-8 encoded and versioned with `schemaVersion`. Writes use a temporary file followed by replacement. Unsupported versions and invalid values are reported rather than silently reset.

Current keys:

| Key | Default | Description |
|---|---|---|
| `schemaVersion` | `1` | Settings data schema |
| `dock.edge` | `bottom` | `top` or `bottom` |
| `dock.monitorDeviceName` | `null` | Windows display device name; `null` selects the primary display |
| `dock.size` | `medium` | `small`, `medium` or `large` |
| `dock.theme` | `midnight` | `black`, `white`, `liquid-glass`, `ios-glass` or `midnight`; rendered over the Windows Mica system backdrop |
| `pinnedApps` | `[]` | User-selected app names and paths |
| `enabledWidgets` | `clock`, `cpu`, `memory`, `media` | IDs of selected built-in dock widgets |

Dock edge, monitor, size and theme are editable through the Settings dialog. Widgets are toggled with the Dock's **Widgets** picker.

Secrets and access tokens must never be written to this JSON file. Use DPAPI or a platform token store when online providers are added.
