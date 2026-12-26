# Emoji Picker v5.1.0 — draft for review

> Local review draft. This version has not been tagged, pushed or published as a GitHub Release.

## Highlights

- **Skin tone preferences now show up in the grid.** Pick a Default skin tone and tone-capable emoji are immediately painted in that variant across categories, search results, Favorites and Recently Used. The variant popup still lists every choice and highlights the variant currently shown; mixed-tone and other special variants stay in the popup.
- **Stable emoji identity.** Favorites, recents and search stay keyed by the original base emoji, not by the toned character. Existing toned favorites and recents from v5.0 are merged into their base emoji on first load (keeping order, pinned state and combined usage counts).
- **Global display preference wins.** A selected non-Standard default tone takes priority over a remembered per-emoji tone in the grid and for ordinary clicks; remembered tones apply only while the default is Standard. The Settings wording explains this, and "Forget remembered tones" now refreshes the picker preview immediately.
- **Variant artwork is warmed for the selected tone.** Prefetch includes the chosen default tone's variants and remembered tones, and changing the default tone starts a background fetch so emoji do not sit on loading placeholders.
- **New glass Settings design.** The onboarding's frosted-glass visual language now carries through Settings: real DWM blur/acrylic (or the built-in aurora look), drifting starfield, pearl headings, glass cards, frosted sliders, custom-drawn switches and pill buttons, a glass tab strip and a custom close button. The layout follows the supplied mockups' two-column orientation: theme/emoji appearance beside skin tones/About, opening/inserting beside startup/languages, theme form beside tint/gloss controls, and About/Updates beside Welcome tour/Credits. The Theme Editor keeps its live picker preview.
- **Classic design stays available.** New **Labs → Design** setting: **Glass — onboarding-style Settings (new)** is the v5.1 default; **Classic — pretty onboarding + simple Settings** restores the original simple menu. Both designs keep the same pretty onboarding and welcome tour; only the Settings window changes. Switching designs reopens Settings immediately and the Labs tab stays available.
- **Hidden Labs tab with a logo gesture.** Click the app logo (the About orb) five times within about five seconds to unlock Labs. Each click gives a subtle pulse and fills a tiny progress dot; success shows "Labs unlocked" under the orb and adds the Labs tab. Repeat the gesture to hide Labs again. The unlock persists in `settings.json` (`labsUnlocked`). The compile-time `SettingsWin.EnableLabs` switch remains a developer override that always shows Labs.
- **Version 5.1.0** in file metadata, installer script and About.

## Upgrade notes

- Existing settings and user data are kept. `settings.json` gains `labsUnlocked`, `settingsStyle` and glass window size fields; missing values migrate silently.
- Glass Settings is the default for v5.1; choose Classic in Labs if you prefer the previous simple Settings window.
- The welcome tour is unchanged. First-run installation still opens it, then opens Settings in the selected design.

## Assets

- Installer: `EmojiPicker-Setup-5.1.0.exe`
- Portable: `EmojiPicker-Portable-5.1.0.zip`
- Checksums: `SHA256SUMS.txt`

Nothing has been published: no tag, push or GitHub Release was created for this draft.
