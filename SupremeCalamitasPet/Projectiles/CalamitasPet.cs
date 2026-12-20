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
	// ai[1]: continuous 0..1 flight blend; localAI[1] counts airborne ground ticks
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
		private const float FxFadeInTicks = 18f;    // flight effects fade in over this many ticks after take-off
		private const float LandingFadeTicks = 20f; // ...and fade out over this many ticks after landing

		private static Asset<Texture2D> BossTex;
		private static Asset<Texture2D> WitchTex;

		public override void SetStaticDefaults()
		{
			Main.projFrames[Type] = 1; // default texture is one boss frame; full animation happens in PreDraw
			Main.projPet[Type] = true;
			ProjectileID.Sets.TrailCacheLength[Type] = 13;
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

		// Keep the phase continuous even when landing is interrupted.
		private float FlightFxAlpha() => MathHelper.SmoothStep(0f, 1f, Projectile.ai[1]);

		private void FacePlayer(Player player)
		{
			// The hover offset switches sides when the player turns. It is a
			// steering destination, NOT the point the pet should look at.
			float dx = player.Center.X - Projectile.Center.X;
			if (Math.Abs(dx) > 8f)
				SetFacing(dx);
			else if (Projectile.ai[2] == 0f)
				SetFacing(player.direction);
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
			return tile.LiquidAmount > 32;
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
				if (!tile.HasTile || tile.IsActuated)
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
				Projectile.localAI[1] = playerGrounded ? 0f : Projectile.localAI[1] + 1f;
				bool wantFly = distToPlayer > 340f || inWater || !hasGround || player.gravDir != 1f
					|| Projectile.localAI[1] > 10f || (playerGrounded && player.Bottom.Y < groundTopY - 52f);
				if (wantFly)
				{
					Projectile.ai[0] = 1f;
					Projectile.localAI[1] = 0f;
					Projectile.localAI[0] = 0f;
					Vector2 feet = Projectile.Bottom;
					Projectile.Resize(FlyW, FlyH);
					Projectile.Bottom = feet;
					Projectile.velocity.Y = Math.Min(Projectile.velocity.Y, -1f);
					SpawnEmberPuff(8);
					if (Projectile.owner == Main.myPlayer)
						Projectile.netUpdate = true;
				}
				else
				{
					if (Landing)
					{
						Projectile.ai[1] = Math.Max(0f, Projectile.ai[1] - 1f / LandingFadeTicks);
						if (Projectile.ai[1] <= 0f)
							Projectile.ai[0] = 0f;
					}
					WalkOnGround(player, groundTopY);
					UpdateEffects();
					return;
				}
			}

			Fly(player, playerGrounded, inWater, hasGround, groundTopY, distToPlayer);
			UpdateEffects();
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
			// Ignore the tiny braking drift when settling at the follow spot.
			if (Math.Abs(Projectile.velocity.X) > 0.4f)
				SetFacing(Projectile.velocity.X);
			else if (Math.Abs(dx) > 8f)
				SetFacing(dx);
			else
				FacePlayer(player);
		}

		private void Fly(Player player, bool playerGrounded, bool inWater, bool hasGround, float groundTopY, float distToPlayer)
		{
			if (Projectile.width != FlyW || Projectile.height != FlyH)
				Projectile.Resize(FlyW, FlyH);

			Projectile.ai[1] = Math.Min(1f, Projectile.ai[1] + 1f / FxFadeInTicks);
			FacePlayer(player);

			// Land when the player is on foot on roughly the same level and there is
			// walkable ground under her; otherwise hover beside/above the player.
			bool canLand = playerGrounded && !inWater && hasGround && player.gravDir == 1f && distToPlayer < 300f
				&& Math.Abs(player.Bottom.Y - groundTopY) <= 52f;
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
				Projectile.localAI[0] = 0f;
				FacePlayer(player);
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

			if (canLand && Math.Abs(Projectile.Bottom.Y - groundTopY) < 3f && Math.Abs(toTarget.X) < 24f && Math.Abs(Projectile.velocity.Y) < 2.5f)
			{
				// Keep the current phase, including on a short hop.
				Projectile.ai[0] = 2f;
				Projectile.Resize(GroundW, GroundH);
				Projectile.position.Y = groundTopY - Projectile.height;
				Projectile.velocity.Y = 0f;
				Projectile.velocity.X *= 0.5f;
				SpawnEmberPuff(6);
				if (Projectile.owner == Main.myPlayer)
					Projectile.netUpdate = true;
			}
		}

		private void UpdateEffects()
		{
			float amount = FlightFxAlpha();
			if (Main.dedServ || amount <= 0f)
				return;
			Lighting.AddLight(Projectile.Center, 0.5f * amount, 0.12f * amount, 0.07f * amount);
			if (Main.GameUpdateCount % 4 == 0 && Main.rand.NextFloat() < amount)
			{
				Vector2 pos = Projectile.Bottom + new Vector2(Main.rand.NextFloat(-16f, 16f), -4f);
				Dust ember = Dust.NewDustDirect(pos, 2, 2, DustID.Torch, -Projectile.velocity.X * 0.06f,
					Main.rand.NextFloat(-0.6f, 0.6f), 0, new Color(255, 130, 50), 0.6f + 0.6f * amount);
				ember.noGravity = true;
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
			Main.spriteBatch.Draw(texture, drawPos, frame, new Color(255, 70, 40, 80) * (0.24f * alphaScale), 0f, origin, 1.35f, effects, 0f);

			// Flame aura: 7 copies slowly orbiting at a slight scale-up.
			Color auraColor = new Color(255, 60, 35, 100) * (0.16f * alphaScale);
			float auraRadius = MathHelper.Lerp(3f, 4.25f, (float)Math.Cos(Main.GlobalTimeWrappedHourly * 4f) * 0.5f + 0.5f);
			for (int i = 0; i < 7; i++)
			{
				Vector2 offset = (MathHelper.TwoPi * i / 7f + Main.GlobalTimeWrappedHourly * 4f).ToRotationVector2() * auraRadius;
				Main.spriteBatch.Draw(texture, drawPos + offset * alphaScale, frame, auraColor, 0f, origin, 1.05f, effects, 0f);
			}

			// Afterimages at recent positions, only once she has been airborne a
			// little while (so every recorded slot is a flight position) and is
			// actually moving.
			float trail = MathHelper.SmoothStep(0f, 1f, (Projectile.velocity.Length() - 1.5f) / 4f);
			if (trail > 0f)
			{
				Vector2 bob = new Vector2(0f, MathF.Sin(Main.GlobalTimeWrappedHourly * 5.4f) * 3f * alphaScale);
				for (int idx = 3; idx <= 12; idx += 3)
				{
					if (idx >= Projectile.oldPos.Length || idx >= Projectile.localAI[0])
						break;
					Vector2 old = Projectile.oldPos[idx];
					if (old == Vector2.Zero)
						continue;
					Vector2 ghostPos = old + new Vector2(Projectile.width, Projectile.height) / 2f - Main.screenPosition + bob;
					float a = (16f - idx) / 16f * 0.32f * alphaScale * trail;
					Color ghostColor = Color.Lerp(Color.White, new Color(255, 90, 50), 0.5f) * a;
					Main.spriteBatch.Draw(texture, ghostPos, frame, ghostColor, 0f, origin, 1f, effects, 0f);
				}
			}
		}

		public override bool PreDraw(ref Color lightColor)
		{
			int tick = (int)(Main.GameUpdateCount % 12600);
			float mix = FlightFxAlpha();
			float speed = Math.Abs(Projectile.velocity.X);
			int walk = speed > 0.4f ? 2 + (tick / (speed > 4f ? 4 : 7)) % 14 : (tick % 300 < 8 ? 20 : 0);
			Rectangle witch = new Rectangle(0, walk * WitchHeight, WitchWidth, WitchHeight);
			Rectangle boss = GetBossFrame(Projectile.velocity.Y < -1.5f || Projectile.velocity.Length() > 8f, tick);
			// Native sheets look in opposite directions. Align both at their
			// visible feet (row 47) so resizing the hitbox cannot pop the sprite.
			SpriteEffects wf = Facing > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
			SpriteEffects bf = Facing < 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
			Vector2 feet = Projectile.Bottom - Main.screenPosition;
			feet.Y += MathHelper.Lerp(2f, -4f + MathF.Sin(Main.GlobalTimeWrappedHourly * 5.4f) * 3f, mix);
			feet = new Vector2((int)feet.X, (int)feet.Y);
			Vector2 bossOrigin = new Vector2(30f, 30f);
			Vector2 bossPos = feet - new Vector2(0f, 18f);
			if (mix > 0f)
				DrawFlightEffects(BossTex.Value, boss, bossOrigin, bossPos, bf, mix);
			if (mix < 1f)
				Main.spriteBatch.Draw(WitchTex.Value, feet, witch, lightColor * (1f - mix), 0f, new Vector2(23f, 48f), 1f, wf, 0f);
			if (mix > 0f)
				Main.spriteBatch.Draw(BossTex.Value, bossPos, boss, lightColor * mix, 0f, bossOrigin, 1f, bf, 0f);
			return false;
		}
	}
}
