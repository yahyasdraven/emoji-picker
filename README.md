# Emoji Picker v5

A lightweight, private Windows tray emoji picker built with .NET 11 and WPF. Open it with `Win + .`, type to search, and press Enter to insert an emoji without losing focus in the app you are using.

- No accounts, ads, telemetry, analytics or API keys.
- Settings, favorites, recents and themes stay on your computer in `%APPDATA%\EmojiPicker`.
- Network access is only used for emoji data/images you request, plus the optional GitHub Releases update check.

## Requirements

Windows 10 or Windows 11, x64. The published build is self-contained and does not require a separate .NET installation.

## Build

```powershell
dotnet publish -c Release -r win-x64 --self-contained true
```

The publish output is `bin\Release\net11.0-windows\win-x64\publish\`. Launch switches `--settings` and `--onboarding` are available for testing.

### Installer and portable package

Install Inno Setup 7, publish the app as above, then run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1
```

The script uses Inno Setup's `ISCC.exe` to compile `EmojiPicker.iss` and writes `dist\EmojiPicker-Setup-5.4.0.exe`, `dist\EmojiPicker-Portable-5.4.0.zip`, and `dist\SHA256SUMS.txt`. The installer is per-user, installs to `%LOCALAPPDATA%\Programs\Emoji Picker`, offers an optional desktop shortcut, and preserves `%APPDATA%\EmojiPicker` on uninstall. Release builds are unsigned unless a code-signing certificate is supplied separately, so Windows SmartScreen may warn.

For the updater, keep the asset names `EmojiPicker-Setup-<version>.exe` and `SHA256SUMS.txt` on the GitHub Release. The updater checks the installer against SHA-256 before launching it silently with `/RelaunchAfterUpdate=1`.

## Features

- Searchable emoji grid with categories, favorites, recents, skin tones and variant picker.
- **Default skin tone shown in the grid:** choosing a default tone immediately paints tone-capable emoji in that variant across categories, search, Favorites and Recently Used. Favorites, recents and search remain keyed by the original emoji. The variant popup still shows every choice, with the variant currently shown highlighted. A selected default tone always wins over a remembered per-emoji tone; remembered choices apply only while the default is Standard. Legacy toned favorites/recents are folded back into their base emoji on first load.
- Adjustable popup appearance, including real Windows blur and a Theme Editor for custom glass themes.
- **Two Settings designs, one pretty onboarding:** the glass Settings window carries the welcome tour's frosted-glass language into every tab. Switch in **Appearance → Theme & glass → Settings Theme** (the first option) between **Glass · onboarding style** (default) and **Classic · simple menu** (the original pretty onboarding + simple Settings window). The shared six-slide tour explains both looks: **Make it yours** shows two emoji-picker colour moods side by side, then **Keep it simple, or stay fancy.** previews Classic and Glass Settings before **Open Settings**.
- **Refined glass chrome and density (v5.2–v5.3):** Settings uses the same DWM blur, veil, gloss and rounded-window treatment as the onboarding; its backdrop has no stars and no animation, and its category cards use the onboarding's dark-veil tint with 7px corners and no bright rim. The title bar and tab row are slimmer; the whole pill of every tab is a hit target even before it is hovered, while the tabs keep their large click targets. Drag the window from anywhere in the top band (from the very top edge down through the tab row). At the top-right is a Windows 10 style caption group with the glass styling kept: transparent 38×28 cells with thin white line glyphs at rest; hovering Minimize gives a frosted white-glass backdrop, hovering Close gives a red glass backdrop, and Maximize is greyed out, disabled and never highlights. Appearance and Preferences fit at the default window size without a scrollbar. The first-page About card is a compact orb-and-wordmark card, and the Appearance columns equalize their bottoms so the About backdrop ends flush with Emoji appearance.
- **HEX colour picker in the Theme Editor (v5.4):** click any colour swatch next to Gradient top, Gradient bottom, Text colour or Accent colour to open a picker popup with a saturation/value square, hue slider, colour preview and editable HEX field. Picking updates the theme preview live; Done keeps the colour and Cancel restores the previous one. The HEX boxes remain directly editable and keep their `#RRGGBB` validation. Works in both Glass and Classic Settings.
- Clear-glass welcome tour with bundled original artwork and animated stars (onboarding only — Settings has no stars).
- Configurable global shortcut in **Settings → Preferences → Opening the picker**. Keyboard chords, middle mouse button, Mouse 4 and Mouse 5 are supported. Mouse shortcuts always open at the pointer. **Reset to Win + .** restores the default.
- **Settings → Preferences → Startup & resources → Show the Emoji Picker icon in the system tray** can be unchecked to keep the app running as a background process with only the shortcut. The picker's gear button opens Settings, and the same section has an explicit **Quit Emoji Picker** button.
- **Settings → About → Updates** can check GitHub Releases manually and optionally check automatically. Updates are offered only when the published app version is newer and a verified installer asset exists; release-description edits alone do nothing. Reminder choices are stored per version.

## Branding and privacy

Ko-fi, GitHub and product branding are compiled into the app; no external `branding.json` overrides them. User settings never contain credentials.

## Labs and the hidden unlock

The Labs tab (visual tuning for the onboarding glass and window size) is hidden by default. Click the app logo on the **About** tab **five times within about five seconds** to unlock it. The logo keeps the ordinary arrow cursor. Each click gives a small pulse and fills a subtle progress dot; the fifth shows "Labs unlocked" and adds the tab. The unlock persists in `settings.json` (`labsUnlocked`). Doing the same five clicks again hides the tab.

The compile-time switch near the top of `SettingsWin` in `EmojiPicker.cs` remains a developer override that forces Labs on regardless of the saved unlock state:

```csharp
public const bool EnableLabs = false;
```

Change it to `true` for local design work and rebuild.

## Assets and licenses

- Inter Display Regular and SemiBold are bundled in `assets/fonts` under the SIL Open Font License 1.1. The license is in `assets/licenses/Inter-OFL.txt`. No Apple SF Pro font is included.
- `assets/app.ico` is the full-bleed glossy orb used for the executable/desktop/program icon. `assets/tray-icon.ico` is the separate supplied blue smiley used for the system tray and window title bars. `assets/about-orb.png` renders the same orb artwork in the About panel.
- `assets/onboarding-picker-warm.png`, `assets/onboarding-picker-cool.png`, `assets/onboarding-settings-glass.png`, and `assets/onboarding-settings-classic.png` are the supplied picker/Settings captures used on the last two tour slides; the Settings images are cropped to compact top-left previews.
- Emoji artwork: Google Noto Emoji (Apache-2.0) and Twemoji (CC-BY 4.0).
- Emoji keywords: Unicode CLDR (Unicode License).

## Repository hygiene

`bin/`, `obj/`, local settings and build logs are ignored. Release artifacts should not contain `.pdb` files, and the distribute-ready source history should not contain the earlier proprietary font.
