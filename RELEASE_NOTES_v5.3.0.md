# Emoji Picker v5.3.0 — draft for review

> Local review draft. Not tagged, pushed or published as a GitHub Release.
> v5.1 and v5.2 remain available locally as fallbacks (`..\emoji v5 1`, `..\emoji v5 2`).

## v5.3 refinements

- **Settings Theme is the first option in Appearance → Theme & glass**, above the picker Theme / Glass engine rows, and is
  labelled exactly **Settings Theme**. It is present in both Glass and Classic and switches designs as before.
- **Reliable tab hitboxes.** Every glass tab now paints a transparent full-pill hit surface in all states, so the whole
  drawn area is clickable when the pointer enters from any direction — including the bottom padding — instead of only
  after hovering the text. The window no longer starts dragging when the pointer approaches a tab from below.
- **Appearance columns end flush.** The glass Appearance page uses aligned two-column sizing: the shorter column's last
  card (Emoji appearance) stretches so its backdrop bottom is exactly level with the About backdrop, at the natural
  content height rather than the viewport bottom.
- **Windows 10 style caption group with glass kept.** Three touching 38×28 transparent caption cells hug the top-right
  window edge and show thin white line glyphs at rest. Hovering **Minimize** gives it a light frosted-glass backdrop;
  hovering **Close** gives it a glossy red glass backdrop with a white X; **Maximize** is greyed out, disabled and
  never highlights (clicks are swallowed and never drag). Each cell has a full-cell hit surface even at rest.
- All v5.2 refinements remain: onboarding-matched star-free static backdrop and dark-veil 7px cards with no rim,
  same DWM blur/veil/gloss, blur re-arm on activation, compact title bar/tabs with no scrollbar on Appearance or
  Preferences, large top-band drag hitbox, polished orb About card, Ko-fi `yahyasdraven`, arrow cursor for the hidden
  About-orb Labs gesture.
- All v5.1 features remain: skin-tone grid display override, base-keyed favorites/recents/search + legacy migration,
  prefetched tone artwork, persisted Labs unlock/hide gesture, Glass/Classic designs.

## Version

- **5.3.0** in file metadata, installer script and About.
- Local review assets: `EmojiPicker-Setup-5.3.0.exe`, `EmojiPicker-Portable-5.3.0.zip`, `SHA256SUMS.txt`.

Nothing has been published for v5.1, v5.2 or v5.3.
