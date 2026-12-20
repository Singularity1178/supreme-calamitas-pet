using Terraria.ModLoader;

namespace SupremeCalamitasPet
{
	public class SupremeCalamitasPet : Mod
	{
	}

	public class SupremeCalamitasPetPlayer : ModPlayer
	{
		public bool hasPet;

		public override void ResetEffects()
		{
			hasPet = false;
		}
	}
}
