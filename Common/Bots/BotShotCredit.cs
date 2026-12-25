using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using AutoTerraMod.Common.Systems;

namespace AutoTerraMod.Common.Bots;

public sealed class BotShotCredit : GlobalProjectile
{
	public override void OnSpawn(Projectile projectile, IEntitySource source)
	{
		if (!BotWorldSystem.IsRunning || projectile.owner < BotWorldSystem.FirstAvatarSlot)
			return;
		if (BotWorldSystem.BotByAvatar(projectile.owner) is Bot bot)
			Bosses.BossCredit.RegisterShot(projectile, bot);
	}
}
