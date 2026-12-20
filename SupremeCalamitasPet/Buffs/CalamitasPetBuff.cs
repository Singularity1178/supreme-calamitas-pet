using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SupremeCalamitasPet.Projectiles;

namespace SupremeCalamitasPet.Buffs
{
	public class CalamitasPetBuff : ModBuff
	{
		public override void SetStaticDefaults()
		{
			Main.buffNoTimeDisplay[Type] = true;
			Main.vanityPet[Type] = true;
		}

		public override void Update(Player player, ref int buffIndex)
		{
			player.buffTime[buffIndex] = 18000;
			player.GetModPlayer<SupremeCalamitasPetPlayer>().hasPet = true;
			bool petNotSpawned = player.ownedProjectileCounts[ModContent.ProjectileType<CalamitasPet>()] <= 0;
			if (petNotSpawned && player.whoAmI == Main.myPlayer)
			{
				Projectile.NewProjectile(player.GetSource_Buff(buffIndex), player.Center, Vector2.Zero, ModContent.ProjectileType<CalamitasPet>(), 0, 0f, player.whoAmI);
			}
		}
	}
}
