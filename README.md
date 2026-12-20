# Supreme Calamitas Pet — handoff for Astra

Personal tModLoader mod: a pet item (Supreme Calamitas Egg) that summons a
full-size Supreme Calamitas follower. Original lives in
`Documents\My Games\Terraria\tModLoader\ModSources\SupremeCalamitasPet`;
this folder is a clean copy (no `bin/`/`obj/`) for fixing.

## The known issue: walking direction

**Please verify/fix the walking-form facing in-game.** History:

- Flying form facing is correct and should not be touched (boss sheet:
  flip horizontally only when facing left).
- Walking (Brimstone Witch) form has repeatedly looked flipped in-game.
  Current state in `SupremeCalamitasPet/Projectiles/CalamitasPet.cs`,
  `PreDraw`, ground branch (~line 468): ground flip is *inverted* vs flight
  (`Facing > 0` flips). The opposite rule was tried and walking still
  looked flipped, so please test in-game: walk left, walk right, reverse
  direction repeatedly, and check the landing swap (flying → walking).
- `Facing` itself is set in `WalkOnGround` (movement direction first,
  then toward-move-target, then `player.direction` when idle) and in
  `Fly` (45px deadzone hysteresis — fixed an infinite flip-flop while
  hovering still; don't remove).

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
  Deliberately no circular forcefield/shield. On landing (`ai[0] == 2`)
  the effects fade out over 16 ticks while she walks; on take-off they
  fade in over 10 ticks.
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
