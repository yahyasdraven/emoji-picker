# Emoji Picker v5.2.0 — draft for review

> Local review draft. This version has not been tagged, pushed or published as a GitHub Release.
> v5.1 remains available locally in `..\emoji v5 1` as the fallback.

## What's new in v5.2

### Glass Settings refinements

- **One design language with onboarding.** Settings now uses the onboarding's own veil and gloss recipe and the same
  DWM blur/acrylic path. The extra dark smoke overlay is gone. Category cards use the onboarding step-card tint
  (alpha driven by Milk opacity), **7px corners** and **no bright border or rim** — the darkness alone splits groups.
- **True working blur.** Blur is re-armed when Settings is activated again, replacing a stale desktop snapshot after a
  folder or other window moves behind the window.
- **Rounded window corners fixed.** The window now mirrors the onboarding frame exactly: same corner preference,
  same native window region, and no forced white outline when Rim light is 0.
- **Star-free, static Settings backdrop.** Settings never draws stars and no longer subscribes to per-frame rendering.
  The onboarding keeps its stars and animation; the Labs star controls now explicitly say they apply to onboarding only.
  This removes the lag when previewing/replaying the onboarding over the glass Settings window.
- **Compact title bar and tabs.** Smaller orb/wordmark and tighter padding reclaim vertical space; tab click targets
  stay large, with squarer active pills. Appearance and Preferences fit at the default 980x700 window without scrollbars.
- **Generous drag hitbox.** Settings can be dragged from anywhere in the top band — from the very top edge down through
  the tab row — while tabs, caption buttons and controls keep their own clicks.
- **Aero-style caption buttons.** A glossy glowing Windows-7-style red X for Close, plus a new glass Minimize button.
- **Polished first-page About card.** Small orb + wordmark/title block, support text, action pills, divider and credits;
  its bottom aligns with the Emoji appearance card.
- **Settings theme selector moved to Appearance.** It now lives in **Theme & glass → Settings theme** (no longer in Labs):
  *Glass · onboarding style* (default) or *Classic · simple menu*. Switching reopens Settings immediately; both keep the
  same pretty onboarding. The selector is present in both the glass and classic designs.
- **Labs logo gesture stays secret.** The About orb keeps the normal arrow cursor (no hand/link pointer or tooltip);
  the pulse and five progress dots remain as feedback.
- **Branding:** Ko-fi link is now `https://ko-fi.com/yahyasdraven` (was `babanpic`).

### Carried over from v5.1

- Default skin tone shown immediately in the grid across categories/search/Favorites/Recently Used; base-keyed
  favorites, recents and search; legacy toned entries migrated; variant popup shows all choices and highlights the
  current one; global default tone wins over remembered per-emoji tones; tone artwork warmed in the background.
- Hidden Labs tab unlocked/hidden by clicking the About orb five times within about five seconds; persisted in
  `settings.json` (`labsUnlocked`); compile-time `EnableLabs` override still available.
- Glass and Classic Settings designs, v5.1 version metadata.

## Version

- **5.2.0** in file metadata, installer script and About.
- Local review assets: `EmojiPicker-Setup-5.2.0.exe`, `EmojiPicker-Portable-5.2.0.zip`, `SHA256SUMS.txt`.

Nothing has been published: no tag, push or GitHub Release was created for v5.1 or v5.2.
