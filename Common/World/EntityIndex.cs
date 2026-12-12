using System.Collections;
using System.Collections.Generic;
using AutoTerraMod.Common.Systems;
using Terraria;
using Terraria.ModLoader;

namespace AutoTerraMod.Common.World;

public readonly struct ListView<T> : IReadOnlyList<T>
{
	readonly List<T> list;
	public ListView(List<T> list) => this.list = list;
	public List<T>.Enumerator GetEnumerator() => list.GetEnumerator();
	IEnumerator<T> IEnumerable<T>.GetEnumerator() => list.GetEnumerator();
	IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
	public int Count => list.Count;
	public T this[int index] => list[index];
}

public sealed class EntityIndex : ModSystem
{
	static readonly List<NPC> activeNpcs = new(Main.maxNPCs);
	static readonly List<Projectile> avatarProjectiles = new();
	static readonly List<Projectile> damagingProjectiles = new();

	public static ListView<NPC> ActiveNpcs => new(activeNpcs);
	public static ListView<Projectile> AvatarProjectiles => new(avatarProjectiles);
	public static ListView<Projectile> DamagingProjectiles => new(damagingProjectiles);

	public override void PreUpdateNPCs()
	{
		activeNpcs.Clear();
		for (int i = 0; i < Main.maxNPCs; i++)
		{
			if (Main.npc[i].active)
				activeNpcs.Add(Main.npc[i]);
		}
		avatarProjectiles.Clear();
		damagingProjectiles.Clear();
		for (int i = 0; i < Main.maxProjectiles; i++)
		{
			var projectile = Main.projectile[i];
			if (!projectile.active)
				continue;
			if (projectile.owner >= BotWorldSystem.FirstAvatarSlot && projectile.owner < Main.maxPlayers - 1)
				avatarProjectiles.Add(projectile);
			if (projectile.damage > 0 && (projectile.hostile || projectile.friendly))
				damagingProjectiles.Add(projectile);
		}
	}
}
