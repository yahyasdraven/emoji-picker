# Emoji Picker v5.4.0 — draft for review

> Local review draft. Not tagged, pushed or published as a GitHub Release.
> v5.1, v5.2 and v5.3 remain available locally as fallbacks (`..\emoji v5 1`, `..\emoji v5 2`, `..\emoji v5 3`).

## v5.4 changes

- **A more useful “Make it yours” slide.** The three coloured “Aa” circles are gone. The tour now shows two real
  emoji-picker previews side by side, using the supplied captures: one warm pink/green theme and one cool blue theme.
  The copy now describes choosing a theme, emoji style and size, or designing your own in the Theme Editor.
- **New final slide — “Keep it simple, or stay fancy.”** After “Make it yours” and before the final **Open Settings**
  button, the tour explains that Settings can be a clean classic menu or match the glassy tour. It shows cropped
  Classic and Glass Settings previews side by side (labelled “Classic · simple” and “Glass · fancy”) and says the
  look can be switched anytime in **Settings → Appearance → Settings Theme**.
- **Six slides in both tours.** The glass onboarding and the Labs-only classic Aero tour both include the new final
  slide and the screenshot-pair visuals (six dots, **Next** on slides 1–5, **Open Settings** on slide 6).
- **HEX colour picker in the Theme Editor.** Click any colour swatch to open a picker popup with a saturation/value
  square, hue slider, live colour preview and an editable HEX field. Picking updates the Theme Editor field and live
  theme preview immediately. **Done** keeps the colour and closes the popup; **Cancel** restores the colour that was
  in the field when the picker opened. Invalid HEX text is marked and ignored until it is valid again. The existing
  `#RRGGBB` boxes remain directly editable, and the picker works in both Glass and Classic Settings.
- **New bundled onboarding artwork:** `onboarding-picker-warm.png`, `onboarding-picker-cool.png`,
  `onboarding-settings-glass.png`, and `onboarding-settings-classic.png` (the Settings images are compact top-left crops
  of the supplied screenshots).
- All v5.3 refinements remain: Settings Theme first in Appearance, full-pill tab hitboxes, flush Appearance columns,
  the Windows 10 style glass caption group, and all earlier glass/Classic, skin-tone, Labs and tone-prefetch features.

## Version

- **5.4.0** in file metadata, installer script and About.
- Local review assets: `EmojiPicker-Setup-5.4.0.exe`, `EmojiPicker-Portable-5.4.0.zip`, `SHA256SUMS.txt`.

Nothing has been published for v5.1, v5.2, v5.3 or v5.4.
