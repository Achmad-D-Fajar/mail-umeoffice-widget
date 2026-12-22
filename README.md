# Inbox

A lightweight, warm classic Windows 95/98 desktop widget for **Windows 11** built with **C# (.NET 8 WPF + built-in Edge WebView2)**. It pins neatly to your desktop (survives `Win+D`) and brings together:

- **Multiple Gmail accounts** (for example, a UM campus account and a personal account) in one unified **Unread** / **Read** feed with receiving-email badges, account filter chips, smart importance filtering, a dedicated **Codes** tab for verification/OTP emails (toggleable between separate or combined), two-way read/unread sync, and an in-widget message reader with an **Open in browser** button.
- **UM E-Office (`eofficev2.um.ac.id/inbox_mahasiswa`)** on its own dedicated tab (or side-by-side in **Split view** mode) using Windows' built-in Edge WebView2 session (no password stored by the app). Caches the latest ~200 letters locally in SQLite with instant offline search, sender dropdown, local read/unread tracking, smart category chips (`Events & Undangan`, `Magang & Beasiswa`, `Pelatihan & Lomba`, `Akademik`, `FT`), **Load older**, and built-in PDF preview.

## Features

- **Classic warm Windows 95/98 design** — editable JSON themes (`warm-win95`, `classic-win95`, `amber-crt`, `throwback-ryb-aero`, `throwback-ryb-contrast`) with live hot-reload.
- **Desktop pinned** — stays on the desktop layer behind normal windows even when you press `Win+D`.
- **System tray + auto-start** — lock/unlock position & resize, refresh manually, toggle Windows auto-start.
- **Quiet Windows toast notifications** — alerts for new important unread Gmail messages and new E-Office letters matching your event/opportunity categories.
- **Editable rules without recompiling** — tweak `filters.json` or right-click any email to prioritize or ignore its sender.
- **Local privacy** — Gmail OAuth tokens are encrypted with Windows DPAPI (`CurrentUser`), and E-Office uses a local Edge WebView2 profile. No credentials or tokens are ever committed to Git.

## Quick Setup (100% Free)

### 1. Build and run from source

Requires the **.NET 8 SDK** and Windows 10/11 (Edge WebView2 is pre-installed on Windows 11).

```powershell
dotnet build Inbox.sln --configuration Release
dotnet test Inbox.sln
.\scripts\create-shortcut.ps1
```

That creates a **Inbox** shortcut on your Desktop and Start Menu (you can also recreate the desktop shortcut from **Settings**).

> **Tip:** The title bar **`_` button** hides the widget to the system tray so it keeps syncing; the **`×` button** (or **Exit widget** in Settings / tray menu) closes it completely.

### 2. Connect your Gmail accounts (~3 minutes, no credit card)

The widget uses the official free Gmail API (`gmail.modify` scope, no deletions):

1. Open [Google Cloud Console](https://console.cloud.google.com/) and create a free project (e.g., `Inbox`).
2. Go to **APIs & Services -> Library**, search **Gmail API**, and click **Enable**.
3. Go to **APIs & Services -> OAuth consent screen**:
   - Choose **External** (or Internal if only using Workspace).
   - Fill in app name and your email, skip optional scopes, and under **Test users**, add **every Gmail address** you want to connect.
4. Go to **APIs & Services -> Credentials -> Create Credentials -> OAuth client ID**:
   - Application type: **Desktop app**.
   - Download the JSON file, rename it to `credentials.json`, and place it in:
     ```
     %LocalAppData%\Inbox\credentials.json
     ```
5. Open the widget -> **Settings** -> click **Connect** for **Campus Email** and **Personal Email 1**. Need more personal addresses? Click **Add personal email** to add `Personal Email 2`, `Personal Email 3`, and so on (remember to add each address to **Test users** first). Each inbox badge shows the receiving email address.

> **Note for campus Google Workspace accounts:** If your university blocks unverified personal OAuth apps with an `access_denied` / admin policy error, check that the account is listed under **Test users** in Google Cloud Console first.

### 3. Sign in to UM E-Office

1. Open the **E-Office UM** tab (or **Settings**) and click **Sign in**.
2. Complete UM SSO login directly in the Edge WebView2 window.
3. The window closes automatically once your inbox table loads, and the widget caches the latest ~200 letters locally.

## Customization (No Recompiling Needed)

All runtime config files live in `%LocalAppData%\Inbox\`:

- **`themes/warm-win95.json`** (plus `classic-win95.json`, `amber-crt.json`, `throwback-ryb-aero.json`, and `throwback-ryb-contrast.json`) — edit any hex color or font family; changes reload live.
- **`filters.json`** — edit:
  - `AlwaysImportantSenders` / `AlwaysIgnoreSenders`
  - `Campus` and `Personal` domain & keyword include/exclude rules
  - `EOfficeCategories` keyword chips
  - `NotifyEOfficeCategories` (which E-Office categories trigger toast notifications)
- **`config.json`** — refresh intervals (`5` min Gmail / `15` min E-Office by default), window bounds, pin mode (`DesktopPinned` or `NormalFloating`), lock state, and auto-start.

## Privacy & Security

- Your UM SSO password is never requested or stored by the widget.
- Gmail OAuth refresh tokens are encrypted at rest with Windows DPAPI under `%LocalAppData%\Inbox\tokens\`.
- Local cache (`cache.db`), config, and browser profile (`WebView2Profile/`) stay outside this repository.

## License

MIT — see [LICENSE](LICENSE).
