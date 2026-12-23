# CookiesScraps 1.3.1

Eight client-side skins for Lethal Company v81 (Steam build 22825947).

| Item | Designs |
| --- | --- |
| Stop sign | Cookie Sign, Kirby Sign |
| Yield sign | Starburst Sign, Yeet Sign |
| Flashlight | BeamLight, Sunset |
| Pro-flashlight | BeamLight Pro, Sunset Pro |

## Play

Install via a mod manager, or install BepInEx 5 and merge the ZIP's BepInEx folder into the game folder. Replace any previous CookiesScraps installation. Keep the DLL and the scraps folder together. LethalConfig is optional for manual installs.

Open **LethalConfig → CookiesScraps** in the main menu or pause menu. Each item type starts at a 50% chance of a custom design. Set a chance to 100% to always see a skin or 0% to restore the original. The sliders and sign scanner names apply immediately, including to items already on the ship. Changing a slider only refreshes the matching item type. Hiding names leaves the current skins in place. Without the menu, edit `BepInEx/config/ChocolateCookies.CookiesScraps.cfg` before launching.

## Skin presets

Open **Appearance → Skin preset** in CookiesScraps and apply a choice. It updates existing items and future drops.

| Preset | Appearance |
| --- | --- |
| My chances | Uses your four sliders. This is the default. |
| All skins | Every supported item rolls a custom skin. |
| Originals | All four item types use their original appearances. |
| Signs only | Both sign types roll skins. Flashlights keep their original appearances. |
| Flashlights only | Both flashlight types roll skins. Signs keep their original appearances. |
| Cookie and Sunset | Cookie Sign, Yeet Sign and both Sunset flashlights. |
| Kirby and BeamLight | Kirby Sign, Starburst Sign and both BeamLight flashlights. |

Switch back to **My chances** to use the slider settings again. Presets leave the slider values untouched. If a custom pack lacks a named design, that item type rolls one of the available skins instead.

## Multiplayer

Join any lobby. Use the same version, packs, preset and chances for matching skins. A sign can update when its value arrives.

When the host runs CookiesScraps, each supported item keeps its own random seed in the ship save. It follows the item through moves, stacking and changes in save order. The host shares the seeds and original roll values when a player joins. Guests send nothing. Players without the mod can join normally. Each flashlight keeps its own roll, even when two sit in the same spot. Changing presets still works. Switching back restores the previous rolls.

## Hotbar and vanilla hosts

Open **LethalConfig → CookiesScraps → Appearance**. Both options apply immediately.

- **Variant hotbar icons** starts on. Each local slot uses a preview of the selected sign or flashlight skin. Changing presets updates pocketed items too. Turn this off to restore the game icons. Other players can choose independently. The bundled icons come from a pre-rendered sheet. A replacement texture gets its own cached preview on first pickup, even if the filename is unchanged.
- **Stable on vanilla hosts** starts off for variety. Enable it on each participating client to match signs by type and face value, and flashlights by type on a host without CookiesScraps. Moving, stacking and reloading will keep the design while those inputs and your settings stay the same. All regular flashlights will match one another, as will all pro-flashlights. The game provides no permanent item ID to separate identical copies.

When an unmodded host sends values for objects at exactly the same distance, the game can apply them to different items on each client. For appearance only, stable mode sorts the tied values and assigns them by item type, then network ID. This keeps one type from taking another type’s set of designs when the pile reloads in a different order. Friends agree on the resulting looks, but the original individual design of a mixed stack can change. Scanner values and sale prices remain under game control.

Stable mode uses the host’s Steam ID when the game supplies it. LAN uses a shared fallback. No host identifiers are saved by this mod. With the option off, items in orbit use their position as a fallback and can change appearance after a move and reload. Neither option changes saves on vanilla hosts. When the host runs the mod, individual saved rolls take priority.

Only your local textures and sign scanner labels change. Players without the mod see ordinary items. Item prices, damage, light beams, batteries and inventory names stay unchanged. CookiesScraps adds no network objects.

## Add skins

Put a PNG and a JSON file in the scraps folder. Use the corresponding item's UV layout. Each JSON file contains a list, for example

```json
[
  { "type": "StopSign", "name": "My Sign", "texture": "MySign.png", "weight": 2 }
]
```

The available types are `StopSign`, `YieldSign`, `Flashlight` and `ProFlashlight`. Use a plain filename. Weight defaults to 1 and can range from 1 to 1,000. Weights only compare designs of the same type. The loader accepts up to 256 designs per type and reads files in ordinal filename order. Use the same filenames and JSON order on every modded client. Restart after changing files.

The old material field is ignored. CookiesScraps uses the original game shader and matches the stock texture name, so another mod replacing the same material may take priority.
