# Supreme Calamitas Pet

Personal tModLoader mod: a pet item (Supreme Calamitas Egg) that summons a
full-size Supreme Calamitas follower. Original lives in
`Documents\My Games\Terraria\tModLoader\ModSources\SupremeCalamitasPet`;
this folder is a clean copy (no `bin/`/`obj/`).

## v1.1 (Astra)

- Facing reworked: she faces her movement and looks toward the player at
  rest; in flight she looks at the player, turning as she crosses, with an
  8px center range that holds facing (no overhead flicker). Walk/reverse
  and hover behavior still needs in-game playtesting — v1.1 was compiled
  and packaged but not playtested.
- Flight is now a continuous 0..1 blend (`ai[1]`, SmoothStep): both shapes,
  bob, glow, light and embers ease in over 18 ticks after take-off and out
  over 20 ticks after landing; short hops retain the current blend.
  Trails fade with speed.
- Earlier history: walking-form facing repeatedly looked flipped in-game
  under both flip rules; flight facing (boss sheet flip only when facing
  left) was correct. The 45px hover deadzone fixed an infinite facing
  flip-flop while hovering still — don't remove the hysteresis.

## What the mod does

- **Ground:** Brimstone Witch town-NPC sheet (`Assets/WitchSheet.png`,
  verbatim from Calamity 1.4.4 `NPCs/TownNPCs/BrimstoneWitch.png`), native
  46×48 frames at scale 1, NPC hitbox 18×40. Idle frame 0 (+ frame-20
  blink), walk frames 2–15.
- **Flight:** Supreme Calamitas boss sheet (`Assets/BossSheet.png`,
  verbatim hoodless `NPCs/SupremeCalamitas/SupremeCalamitas.png`), native
  60×60 frames at scale 1, boss hitbox 44×44. Only the flying groups:
  Upward Draft (hover) / Faster Upward Draft (climb/hurry). No casting poses.
- **Flight effects:** red bloom, 7 orbiting flame-aura copies, afterimages
  while moving, ember dust + red light, ember puffs on take-off/landing.
  Deliberately no circular forcefield/shield. All flight visuals follow the
  continuous blend above (ease in/out, short hops keep the blend).
- **Item:** `Items/CalamitasEgg.cs` — Demon/Crimson Altar or Ancient
  Manipulator (`TileID.LunarCraftingStation`): 8 Soul of Night,
  8 Soul of Flight, 10 Hellstone Bar, 1 Ectoplasm, 5 Fallen Star.
- Standalone: no Calamity dependency (sprites are embedded).

## Build / test

1. Copy `SupremeCalamitasPet/` into `…\Terraria\tModLoader\ModSources\`
   (the `.csproj` imports `..\tModLoader.targets` from there).
2. `dotnet build SupremeCalamitasPet.csproj -c Release`, **or** in-game
   from the main menu: Mods → Reload.
3. Note: if tModLoader is running, `dotnet build` compiles but packaging
   fails with `TML003` (close the game or use in-game Reload). That's expected.
4. Use the Egg in-game and check walking left/right + direction reversals.
