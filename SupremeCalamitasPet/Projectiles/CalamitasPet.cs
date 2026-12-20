using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SupremeCalamitasPet.Projectiles
{
	// Full-size Supreme Calamitas pet.
	//
	// Ground form: her Brimstone Witch town-NPC sheet, drawn at native size
	// (46x48 frames, scale 1) with the NPC's own 18x40 hitbox. Idle is frame 0
	// (with the NPC's frame-20 blink), walking cycles frames 2-15, as in
	// Calamity's BrimstoneWitch.FindFrame.
	//
	// Flight form: her Supreme Calamitas boss sheet (hoodless), also native
	// size (60x60 frames in a 2x21 grid, scale 1) with the boss's 44x44
	// hitbox. She uses the boss's flying groups only: group 0 (Upward Draft)
	// when hovering/drifting and group 1 (Faster Upward Draft) when climbing
	// or hurrying. The casting/blast groups are attack poses and are not used.
	// While flying she also gets fight-style float effects from the boss's
	// PreDraw (red bloom, orbiting flame aura copies, afterimages while
	// moving, drifting embers and a red light) — but not her circular
	// forcefield or shield.
	//
	// ai[0]: 0 = walking on the ground, 1 = flying, 2 = just landed (walking
	// while the flight effects fade out over LandingFadeTicks)
	// ai[1]: airborne ticks on the ground / effect fade-in ticks while flying /
	// effect fade-out ticks while landing (context-dependent, see FlightFxAlpha)
	// ai[2]: facing (-1 left, 1 right)
	public class CalamitasPet : ModProjectile
	{
		private const int BossCell = 60;      // boss frame size, also her native draw size
		private const int BossRows = 21;      // boss sheet is 2 cols x 21 rows of cells
		private const int WitchWidth = 46;    // Brimstone Witch NPC frame size = her native draw size
		private const int WitchHeight = 48;
		private const int GroundW = 18;       // Brimstone Witch NPC hitbox
		private const int GroundH = 40;
		private const int FlyW = 44;          // Supreme Calamitas boss hitbox
		private const int FlyH = 44;
		private const float FxFadeInTicks = 10f;    // flight effects fade in over this many ticks after take-off
		private const float LandingFadeTicks = 16f; // ...and fade out over this many ticks after landing

		private static Asset<Texture2D> BossTex;
		private static Asset<Texture2D> WitchTex;

		public override void SetStaticDefaults()
		{
			Main.projFrames[Type] = 1; // default texture is one boss frame; full animation happens in PreDraw
			Main.projPet[Type] = true;
			ProjectileID.Sets.TrailingMode[Type] = 1; // record oldPos for flight afterimages
			if (!Main.dedServ)
			{
				BossTex = ModContent.Request<Texture2D>("SupremeCalamitasPet/Assets/BossSheet");
				WitchTex = ModContent.Request<Texture2D>("SupremeCalamitasPet/Assets/WitchSheet");
			}
		}

		public override void SetDefaults()
		{
			Projectile.netImportant = true;
			Projectile.width = FlyW;
			Projectile.height = FlyH;
			Projectile.friendly = true;
			Projectile.damage = 0;
			Projectile.penetrate = -1;
			Projectile.tileCollide = false;
			Projectile.ignoreWater = true;
		}

		// ai[0]: 0 = walking, 1 = flying, 2 = just landed (walking, flight effects fading out)
		private bool Flying => Projectile.ai[0] == 1f;
		private bool Landing => Projectile.ai[0] == 2f;
		private int Facing => (int)Projectile.ai[2] < 0 ? -1 : 1;

		// 0..1 strength for the flight effects: ramps up after take-off (ai[1]
		// counts up in Fly) and counts down after landing (ai[1] counts down
		// from LandingFadeTicks in the landing state).
		private float FlightFxAlpha()
		{
			if (Flying)
				return MathHelper.Clamp(Projectile.ai[1] / FxFadeInTicks, 0f, 1f);
			if (Landing)
				return MathHelper.Clamp(Projectile.ai[1] / LandingFadeTicks, 0f, 1f);
			return 0f;
		}

		private void SetFacing(float dirX)
		{
			int f = dirX < 0f ? -1 : 1;
			if ((int)Projectile.ai[2] != f)
			{
				Projectile.ai[2] = f;
				if (Projectile.owner == Main.myPlayer)
					Projectile.netUpdate = true;
			}
		}

		// Local-only ember burst for take-off/landing. Dust is never synced, so
		// only the owner's client spawns it (same as vanilla pet particles).
		private void SpawnEmberPuff(int count)
		{
			if (Main.dedServ || Projectile.owner != Main.myPlayer)
				return;
			for (int i = 0; i < count; i++)
			{
				Dust d = Dust.NewDustDirect(
					new Vector2(Projectile.Center.X - 18f, Projectile.Bottom.Y - 12f), 36, 12, DustID.Torch,
					Main.rand.NextFloat(-1.5f, 1.5f), Main.rand.NextFloat(-1.2f, 0.4f), 0, new Color(255, 130, 50), Main.rand.NextFloat(0.9f, 1.6f));
				d.noGravity = true;
			}
		}

		private static bool InLiquid(Vector2 worldPos)
		{
			int tx = (int)(worldPos.X / 16f);
			int ty = (int)(worldPos.Y / 16f);
			if (tx < 0 || tx >= Main.maxTilesX || ty < 0 || ty >= Main.maxTilesY)
				return false;
			Tile tile = Main.tile[tx, ty];
			return tile != null && tile.LiquidAmount > 32;
		}

		// Is the player standing on solid ground (not jumping, flying, swimming, riding a flying mount...)?
		private static bool IsStandingOnGround(Player player)
		{
			if (player.velocity.Y != 0f)
				return false;
			Vector2 feetBelow = new Vector2(player.position.X, player.position.Y + player.height);
			return Collision.SolidCollision(feetBelow, player.width, 4);
		}

		// Top surface (in pixels) of the first solid, non-platform tile in this column,
		// searching from a few tiles above the reference floor level downwards (so ceilings
		// of a 3-high tunnel are skipped, but 1-2 tile steps up are found).
		private static bool TryGetGroundTopY(float x, float referenceBottomY, out float topY)
		{
			topY = 0f;
			int tx = (int)(x / 16f);
			if (tx < 1 || tx >= Main.maxTilesX)
				return false;
			int startTy = (int)(referenceBottomY / 16f) - 3;
			int endTy = startTy + 24;
			if (startTy < 1)
				startTy = 1;
			if (endTy >= Main.maxTilesY)
				endTy = Main.maxTilesY - 1;
			for (int ty = startTy; ty <= endTy; ty++)
			{
				Tile tile = Main.tile[tx, ty];
				if (tile == null || !tile.HasTile)
					continue;
				int type = tile.TileType;
				if (Main.tileSolid[type] && !Main.tileSolidTop[type])
				{
					topY = ty * 16f;
					return true;
				}
			}
			return false;
		}

		public override void AI()
		{
			Player player = Main.player[Projectile.owner];
			if (!player.active)
			{
				Projectile.active = false;
				return;
			}

			SupremeCalamitasPetPlayer modPlayer = player.GetModPlayer<SupremeCalamitasPetPlayer>();
			if (player.dead)
				modPlayer.hasPet = false;
			if (modPlayer.hasPet)
				Projectile.timeLeft = 2;

			float distToPlayer = Vector2.Distance(Projectile.Center, player.Center);
			bool playerGrounded = IsStandingOnGround(player);
			bool inWater = player.wet || InLiquid(player.Center) || InLiquid(player.Bottom - Vector2.UnitY * 6f)
				|| InLiquid(Projectile.Center);
			bool hasGround = TryGetGroundTopY(Projectile.Center.X, player.Bottom.Y, out float groundTopY);

			if (!Flying)
			{
				// Take off: too far behind, in water, over a pit, player has been airborne
				// a little while, or the player is standing more than 3 tiles above the
				// ground under the pet (a wall/platform she cannot walk up).
				bool wantFly;
				if (Landing)
				{
					// Just touched down: count the effect fade-out down, then
					// settle into plain walking. Only the instant take-off
					// conditions apply here (no airborne counter), so a jump
					// right as she lands does not cancel the transition.
					Projectile.ai[1] -= 1f;
					if (Projectile.owner == Main.myPlayer)
					{
						Projectile.netUpdate = true;
						if (!Main.dedServ)
						{
							float a = MathHelper.Clamp(Projectile.ai[1] / LandingFadeTicks, 0f, 1f);
							Lighting.AddLight(Projectile.Center, 0.5f * a, 0.12f * a, 0.07f * a);
						}
					}
					if (Projectile.ai[1] <= 0f)
						Projectile.ai[0] = 0f;
					wantFly = distToPlayer > 340f || inWater || !hasGround || player.gravDir != 1f;
				}
				else if (distToPlayer > 340f || inWater || !hasGround || player.gravDir != 1f)
				{
					wantFly = true;
					Projectile.ai[1] = 0f;
				}
				else if (!playerGrounded)
				{
					Projectile.ai[1] += 1f;
					wantFly = Projectile.ai[1] > 10f;
				}
				else
				{
					Projectile.ai[1] = 0f;
					wantFly = player.Bottom.Y < groundTopY - 52f;
				}

				if (wantFly)
				{
					Projectile.ai[0] = 1f;
					Projectile.ai[1] = 0f; // restart the flight-effect fade-in
					Projectile.Resize(FlyW, FlyH);
					Projectile.velocity.Y = Math.Min(Projectile.velocity.Y, -1f);
					SpawnEmberPuff(8);
					if (Projectile.owner == Main.myPlayer)
						Projectile.netUpdate = true;
				}
				else
				{
					WalkOnGround(player, groundTopY);
					return;
				}
			}

			Fly(player, playerGrounded, inWater, hasGround, groundTopY, distToPlayer);
		}

		private void WalkOnGround(Player player, float groundTopY)
		{
			if (Projectile.width != GroundW || Projectile.height != GroundH)
			{
				Vector2 feet = new Vector2(Projectile.Center.X, Projectile.Bottom.Y);
				Projectile.Resize(GroundW, GroundH);
				Projectile.position.Y = feet.Y - Projectile.height;
			}

			// Walk behind the player, at the player's pace.
			float targetX = player.Center.X - player.direction * 100f;
			float dx = targetX - Projectile.Center.X;
			float desiredVx = MathHelper.Clamp(dx * 0.08f, -6.5f, 6.5f);
			if (Math.Abs(dx) < 4f)
				desiredVx = 0f;
			Projectile.velocity.X = MathHelper.Lerp(Projectile.velocity.X, desiredVx, 0.18f);

			// Feet follow the terrain under her (steps and slopes included, smoothly).
			float desiredCenterY = groundTopY - GroundH / 2f;
			Projectile.velocity.Y = MathHelper.Clamp((desiredCenterY - Projectile.Center.Y) * 0.35f, -6f, 6f);

			// Flight-tick counter resets on the ground — but not during the landing
			// transition, where the fading afterimages still need it.
			if (!Landing)
				Projectile.localAI[0] = 0f;
			// Facing follows actual movement first: when the player reverses,
			// the follow spot jumps to the other side and she crosses over —
			// snapping to player.direction in the deadzone during that crossing
			// made her face backwards while moving. Only when she is (nearly)
			// still near the spot does she face the way the player faces.
			if (Math.Abs(Projectile.velocity.X) > 0.8f)
				SetFacing(Projectile.velocity.X);
			else if (dx > 24f)
				SetFacing(1f);
			else if (dx < -24f)
				SetFacing(-1f);
			else
				SetFacing(player.direction);
		}

		private void Fly(Player player, bool playerGrounded, bool inWater, bool hasGround, float groundTopY, float distToPlayer)
		{
			if (Projectile.width != FlyW || Projectile.height != FlyH)
				Projectile.Resize(FlyW, FlyH);

			// Fade the flight effects in after take-off.
			if (Projectile.ai[1] < FxFadeInTicks)
			{
				Projectile.ai[1] += 1f;
				if (Projectile.owner == Main.myPlayer)
					Projectile.netUpdate = true;
			}

			// Land when the player is on foot on roughly the same level and there is
			// walkable ground under her; otherwise hover beside/above the player.
			bool canLand = playerGrounded && !inWater && hasGround && player.gravDir == 1f && distToPlayer < 300f
				&& Math.Abs(player.Bottom.Y - groundTopY) < 60f;
			Vector2 target;
			if (canLand)
			{
				float targetX = player.Center.X - player.direction * 100f;
				target = new Vector2(targetX, groundTopY - FlyH / 2f);
			}
			else
			{
				target = player.Center + new Vector2(-player.direction * 60f, -70f);
			}

			Vector2 toTarget = target - Projectile.Center;
			float d = toTarget.Length();

			if (d > 2400f) // hopelessly far: snap back to the player, like vanilla pets
			{
				Projectile.Center = player.Center + new Vector2(-player.direction * 60f, -70f);
				Projectile.velocity = Vector2.Zero;
				if (Projectile.owner == Main.myPlayer)
					Projectile.netUpdate = true;
				return;
			}

			float maxSpeed = d > 700f ? 24f : d > 300f ? 16f : 11f;
			Vector2 desired = toTarget * 0.09f;
			if (desired.Length() > maxSpeed)
				desired = desired.SafeNormalize(Vector2.UnitX) * maxSpeed;
			Projectile.velocity = Vector2.Lerp(Projectile.velocity, desired, d < 20f ? 0.08f : 0.18f);

			Projectile.localAI[0] += 1f; // ticks spent flying (gates afterimages)
			// Facing hysteresis: only turn when the target is well to one side.
			// Near the hover spot her steering velocity oscillates across any
			// small threshold, which used to flip her facing every few ticks
			// forever while standing still. Inside the deadzone she simply
			// keeps her current facing; it still turns promptly when the
			// player turns around (the target jumps ~120px to the other side).
			if (toTarget.X > 45f)
				SetFacing(1f);
			else if (toTarget.X < -45f)
				SetFacing(-1f);

			// Fight-style float dressing: red light + embers drifting off her robe.
			if (!Main.dedServ && Projectile.owner == Main.myPlayer)
			{
				Lighting.AddLight(Projectile.Center, 0.5f, 0.12f, 0.07f);
				if (Main.GameUpdateCount % 4 == 0)
				{
					Vector2 emberPos = Projectile.Bottom + new Vector2(Main.rand.NextFloat(-16f, 16f), Main.rand.NextFloat(-6f, 2f));
					Dust ember = Dust.NewDustDirect(emberPos, 2, 2, DustID.Torch,
						-Projectile.velocity.X * 0.06f + Main.rand.NextFloat(-0.4f, 0.4f),
						Main.rand.NextFloat(0.2f, 0.9f), 0, new Color(255, 130, 50), Main.rand.NextFloat(0.8f, 1.4f));
					ember.noGravity = true;
				}
			}

			if (canLand && Math.Abs(Projectile.Bottom.Y - groundTopY) < 10f && Math.Abs(toTarget.X) < 24f && Math.Abs(Projectile.velocity.Y) < 2.5f)
			{
				// Land into the transition state: Witch form at once, but the
				// flight effects fade out over LandingFadeTicks (see AI).
				Projectile.ai[0] = 2f;
				Projectile.ai[1] = LandingFadeTicks;
				Projectile.Resize(GroundW, GroundH);
				Projectile.position.Y = groundTopY - Projectile.height;
				Projectile.velocity.Y = 0f;
				Projectile.velocity.X *= 0.5f;
				SpawnEmberPuff(6);
				if (Projectile.owner == Main.myPlayer)
					Projectile.netUpdate = true;
			}
		}

		// Float effects lifted from the boss fight's PreDraw, minus her circular
		// forcefield/shield: a soft red bloom, the orbiting flame-aura copies
		// from her second phase, and fading afterimages while she moves fast.
		private static Rectangle GetBossFrame(bool fast, int tick)
		{
			int f = fast ? (tick / 3) % 6 : (tick / 6) % 6;
			int index = (fast ? 6 : 0) + f; // 0-5 UpwardDraft, 6-11 FasterUpwardDraft
			return new Rectangle((index / BossRows) * BossCell, (index % BossRows) * BossCell, BossCell, BossCell);
		}

		private void DrawFlightEffects(Texture2D texture, Rectangle frame, Vector2 origin, Vector2 drawPos, SpriteEffects effects, float alphaScale)
		{
			// Soft bloom behind the sprite.
			Main.spriteBatch.Draw(texture, drawPos, frame, new Color(255, 70, 40, (int)(26 * alphaScale)), 0f, origin, 1.35f, effects, 0f);

			// Flame aura: 7 copies slowly orbiting at a slight scale-up.
			Color auraColor = new Color(255, 60, 35, (int)(55 * alphaScale));
			float auraRadius = MathHelper.Lerp(3f, 4.25f, (float)Math.Cos(Main.GlobalTimeWrappedHourly * 4f) * 0.5f + 0.5f);
			for (int i = 0; i < 7; i++)
			{
				Vector2 offset = (MathHelper.TwoPi * i / 7f + Main.GlobalTimeWrappedHourly * 4f).ToRotationVector2() * auraRadius;
				Main.spriteBatch.Draw(texture, drawPos + offset, frame, auraColor, 0f, origin, 1.05f, effects, 0f);
			}

			// Afterimages at recent positions, only once she has been airborne a
			// little while (so every recorded slot is a flight position) and is
			// actually moving.
			if (Projectile.localAI[0] > 14f && Projectile.velocity.Length() > 2.5f)
			{
				Vector2 bob = new Vector2(0f, MathF.Sin((int)Main.GameUpdateCount * 0.09f) * 3f);
				for (int idx = 3; idx <= 12; idx += 3)
				{
					if (idx >= Projectile.oldPos.Length)
						break;
					Vector2 old = Projectile.oldPos[idx];
					if (old == Vector2.Zero)
						continue;
					Vector2 ghostPos = old + new Vector2(Projectile.width, Projectile.height) / 2f - Main.screenPosition + bob;
					float a = (16f - idx) / 16f * 0.32f * alphaScale;
					Color ghostColor = Color.Lerp(Color.White, new Color(255, 90, 50), 0.5f) * a;
					Main.spriteBatch.Draw(texture, ghostPos, frame, ghostColor, 0f, origin, 1f, effects, 0f);
				}
			}
		}

		public override bool PreDraw(ref Color lightColor)
		{
			Texture2D texture;
			Rectangle frame;
			Vector2 origin;
			Vector2 drawPos = Projectile.Center - Main.screenPosition;
			SpriteEffects effects;
			Rectangle bossFrame;
			SpriteEffects bossEffects;
			int tick = (int)Main.GameUpdateCount;

			if (Flying)
			{
				texture = BossTex.Value;
				bool fast = Projectile.velocity.Y < -1.5f || Projectile.velocity.Length() > 8f;
				frame = GetBossFrame(fast, tick);
				bossFrame = frame;
				origin = new Vector2(BossCell / 2f, BossCell / 2f);
				drawPos += new Vector2(0f, MathF.Sin(tick * 0.09f) * 3f); // gentle hover bob
				// Boss sheet is drawn unflipped facing right (Calamity flips it
				// horizontally when she faces left).
				effects = Facing < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
				bossEffects = effects;
			}
			else
			{
				texture = WitchTex.Value;
				int frameIndex;
				if (Math.Abs(Projectile.velocity.X) > 0.4f)
				{
					// Witch walk cycle: frames 2-15 (Calamity's FindFrame bounds),
					// stepping faster the faster she walks.
					int stepTicks = Math.Abs(Projectile.velocity.X) > 4f ? 4 : 7;
					frameIndex = 2 + (tick / stepTicks) % 14;
				}
				else
				{
					// Idle frame 0, with the NPC's occasional frame-20 blink.
					frameIndex = tick % 300 < 8 ? 20 : 0;
				}
				frame = new Rectangle(0, frameIndex * WitchHeight, WitchWidth, WitchHeight);
				origin = new Vector2(WitchWidth / 2f, WitchHeight / 2f);
				drawPos += new Vector2(0f, -2f); // the Witch NPC's gfxOffY
				// In-game verified: the Witch form faces opposite to the boss
				// form for the same Facing value, so the ground flip is inverted
				// relative to flight (flip when facing right). Do not "align"
				// this with the boss rule — that makes walking face backwards.
				effects = Facing > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
				// Boss frame/effects kept for the landing fade-out: while she
				// walks in Witch form, the flight effects still draw the boss
				// sprite (with the boss flip convention) until they fade away.
				bossFrame = GetBossFrame(Projectile.velocity.Length() > 8f, tick);
				bossEffects = Facing < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
			}

			drawPos = new Vector2((int)drawPos.X, (int)drawPos.Y); // snap to pixels, like vanilla NPCs
			float fxAlpha = FlightFxAlpha();
			if (fxAlpha > 0.01f)
				DrawFlightEffects(BossTex.Value, bossFrame, new Vector2(BossCell / 2f, BossCell / 2f), drawPos, bossEffects, fxAlpha);
			Main.spriteBatch.Draw(texture, drawPos, frame, lightColor, 0f, origin, 1f, effects, 0f);
			return false;
		}
	}
}
