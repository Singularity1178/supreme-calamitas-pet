using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SupremeCalamitasPet.Buffs;
using SupremeCalamitasPet.Projectiles;

namespace SupremeCalamitasPet.Items
{
	// Summons the full-size Supreme Calamitas pet. Craftable at an altar.
	public class CalamitasEgg : ModItem
	{
		public override void SetStaticDefaults()
		{
			Item.ResearchUnlockCount = 3;
		}

		public override void SetDefaults()
		{
			Item.DefaultToVanitypet(ModContent.ProjectileType<CalamitasPet>(), ModContent.BuffType<CalamitasPetBuff>());
			Item.width = 38;
			Item.height = 48;
			Item.value = Item.sellPrice(gold: 10);
			Item.rare = ItemRarityID.Red;
		}

		public override void UseStyle(Player player, Rectangle heldItemFrame)
		{
			if (player.whoAmI == Main.myPlayer && player.itemTime == 0)
			{
				player.AddBuff(Item.buffType, 3600, true);
			}
		}

		public override void AddRecipes()
		{
			CreateRecipe()
				.AddIngredient(ItemID.SoulofNight, 8)
				.AddIngredient(ItemID.SoulofFlight, 8)
				.AddIngredient(ItemID.HellstoneBar, 10)
				.AddIngredient(ItemID.Ectoplasm, 1)
				.AddIngredient(ItemID.FallenStar, 5)
				.AddTile(TileID.DemonAltar)
				.Register();
			CreateRecipe()
				.AddIngredient(ItemID.SoulofNight, 8)
				.AddIngredient(ItemID.SoulofFlight, 8)
				.AddIngredient(ItemID.HellstoneBar, 10)
				.AddIngredient(ItemID.Ectoplasm, 1)
				.AddIngredient(ItemID.FallenStar, 5)
				.AddTile(TileID.LunarCraftingStation) // the Ancient Manipulator
				.Register();
		}
	}
}
