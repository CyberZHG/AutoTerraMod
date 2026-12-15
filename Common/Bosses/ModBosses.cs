using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerraMod.Common.Bots;
using AutoTerraMod.Common.Planning;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace AutoTerraMod.Common.Bosses;

public sealed class ModBosses : ModSystem
{
	public static bool CalamityLoaded { get; private set; }

	public static int ModBossCount { get; private set; }

	static readonly Dictionary<string, int> EvilReplacements = new()
	{
		["HiveMind"] = NPCID.EaterofWorldsHead,
		["PerforatorHive"] = NPCID.BrainofCthulhu
	};

	static string InternalName(int npcType) =>
		ContentSamples.NpcsByNetId.TryGetValue(npcType, out var sample) ? sample.ModNPC?.Name : null;

	static bool AllMechs() => NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3;

	static readonly Dictionary<int, Func<bool>> SpineGates = new()
	{
		[NPCID.EyeofCthulhu] = () => NPC.downedBoss1,
		[NPCID.EaterofWorldsHead] = () => NPC.downedBoss2,
		[NPCID.BrainofCthulhu] = () => NPC.downedBoss2,
		[NPCID.SkeletronHead] = () => NPC.downedBoss3,
		[NPCID.WallofFlesh] = () => Main.hardMode,
		[NPCID.TheDestroyer] = AllMechs,
		[NPCID.Retinazer] = AllMechs,
		[NPCID.Spazmatism] = AllMechs,
		[NPCID.SkeletronPrime] = AllMechs,
		[NPCID.Plantera] = () => NPC.downedPlantBoss,
		[NPCID.Golem] = () => NPC.downedGolemBoss,
		[NPCID.CultistBoss] = () => NPC.downedAncientCultist,
		[NPCID.MoonLordCore] = () => NPC.downedMoonlord
	};

	public override void OnWorldLoad() => Build();

	public override void OnWorldUnload()
	{
		BossCatalog.ResetModChallenges();
		BossRituals.ForgetUnobtainable();
		audited = false;
	}

	static bool audited;

	public override void PostUpdateWorld()
	{
		if (audited || !CalamityLoaded || !BotDiagnostics.Enabled || Main.GameUpdateCount < 600)
			return;
		audited = true;
		AuditSummonMaterials();
	}

	static void Build()
	{
		BossCatalog.ResetModChallenges();
		ModBossCount = 0;
		CalamityLoaded = ModLoader.HasMod("CalamityMod");
		if (!ModLoader.TryGetMod("BossChecklist", out var checklist))
		{
			if (CalamityLoaded)
				BotDiagnostics.LogWorld("Calamity is loaded but BossChecklist is not; modded bosses are skipped");
			return;
		}
		if (ReadEntries(checklist) is not { } entries)
			return;
		var bosses = new List<(float progression, int boss, int[] parts, Func<bool> downed, int summon)>();
		var spine = new List<(float progression, int anchor, Func<bool> ready)>();
		foreach (var entry in entries.Values)
		{
			if (entry.GetValueOrDefault("isBoss") is not true)
				continue;
			if (entry.GetValueOrDefault("npcIDs") is not List<int> { Count: > 0 } npcIDs)
				continue;
			if (SpineGates.TryGetValue(npcIDs[0], out var gate))
				spine.Add((Convert.ToSingle(entry.GetValueOrDefault("progression") ?? 0f), npcIDs[0], gate));
			if (entry.GetValueOrDefault("modSource") as string is not { } source || source is "Terraria" or nameof(AutoTerraMod))
				continue;
			if (npcIDs[0] < NPCID.Count)
				continue;
			if (entry.GetValueOrDefault("downed") is not Func<bool> downed)
				continue;
			if (InternalName(npcIDs[0]) is { } name && EvilReplacements.TryGetValue(name, out int vanilla)
				&& BossCatalog.FoldInto(vanilla, npcIDs.ToArray(), downed))
			{
				BotDiagnostics.LogWorld($"folded Calamity {name} into {Lang.GetNPCNameValue(vanilla)} (replaces it on orb/heart smash)");
				continue;
			}
			int summon = (entry.GetValueOrDefault("spawnItems") as List<int> ?? new()).FirstOrDefault(item => item > 0);
			float progression = Convert.ToSingle(entry.GetValueOrDefault("progression") ?? 0f);
			if (summon <= 0)
			{
				BotDiagnostics.LogWorld($"skipping modded boss {Lang.GetNPCNameValue(npcIDs[0])} [{InternalName(npcIDs[0])}]: no summon item registered");
				continue;
			}
			bosses.Add((progression, npcIDs[0], npcIDs.Skip(1).Where(part => part > 0).ToArray(), downed, summon));
		}
		bosses.Sort((left, right) => left.progression.CompareTo(right.progression));
		spine.Sort((left, right) => left.progression.CompareTo(right.progression));
		Func<bool> previous = null;
		foreach (var boss in bosses)
		{
			var earlier = previous;
			var checkpoint = spine.LastOrDefault(point => point.progression <= boss.progression + 0.001f);
			var tier = checkpoint.ready;
			int anchor = checkpoint.ready == null ? -1 : checkpoint.anchor;
			Func<bool> unlocked = () => (tier == null || tier()) && (earlier == null || earlier());
			var challenge = new BossChallenge(boss.boss, boss.parts, boss.downed, false, 0f,
				new BossTrigger[] { new SummonItemTrigger(boss.summon) }, unlocked);
			BossCatalog.AddModChallenge(challenge, anchor);
			var downed = boss.downed;
			previous = () => downed() || BossRituals.SummonUnobtainable(challenge);
			ModBossCount++;
		}
		BotDiagnostics.LogWorld($"added {ModBossCount} modded bosses from BossChecklist (Calamity={CalamityLoaded}): "
			+ string.Join(", ", bosses.Select(boss => $"{Lang.GetNPCNameValue(boss.boss)}@{boss.progression:0.00}")));
	}

	static void AuditSummonMaterials()
	{
		ResourceSources.Warm();
		BotDiagnostics.LogWorld("=== SUMMON MATERIAL AUDIT (Calamity bosses) ===");
		foreach (var challenge in BossCatalog.Challenges.Where(c => c.BossType >= NPCID.Count))
		{
			if (BossRituals.SummonUnobtainable(challenge))
				BotDiagnostics.LogWorld($"[{challenge.Name}] SKIPPED: summon item cannot be obtained in this world");
			foreach (var trigger in challenge.Triggers.OfType<SummonItemTrigger>())
			{
				var leaves = new HashSet<int>();
				var visited = new HashSet<int>();
				CollectLeaves(trigger.Item, leaves, visited, 0);
				foreach (int mat in leaves)
				{
					string flag = ClassifyMaterial(mat);
					if (flag != null)
						BotDiagnostics.LogWorld($"[{challenge.Name}] summon {ItemName(trigger.Item)} <- {flag}");
				}
			}
		}
		BotDiagnostics.LogWorld("=== END SUMMON MATERIAL AUDIT ===");
	}

	static void CollectLeaves(int item, HashSet<int> leaves, HashSet<int> visited, int depth)
	{
		if (item <= 0 || depth > 8 || !visited.Add(item))
			return;
		if (ResourceSources.For(item) != null)
		{
			leaves.Add(item);
			return;
		}
		var recipes = RecipeIndex.For(item);
		if (recipes.Count == 0)
		{
			leaves.Add(item);
			return;
		}
		foreach (var recipe in recipes)
			foreach (var ingredient in recipe.requiredItem)
				CollectLeaves(ingredient.type, leaves, visited, depth + 1);
	}

	static string ClassifyMaterial(int item)
	{
		var source = ResourceSources.For(item);
		switch (source)
		{
			case TileSource tile when !World.TilePresence.AnyExists(tile.TileTypes) && RecipeIndex.For(item).Count == 0:
				return $"UNOBTAINABLE (tiles absent from world): {ItemName(item)} (createTile {tile.TileTypes.FirstOrDefault()})";
			case NpcSource npc when npc.Ground == null && !npc.Critter && !npc.Sky:
				return $"MOB-DROP NO GROUND: {ItemName(item)} from [{string.Join(",", npc.NpcTypes.Select(Lang.GetNPCNameValue))}] biomes=[{BiomeKeysOf(npc.NpcTypes)}]";
			case TileSource tile when tile.Ground == null && item >= ItemID.Count:
				return $"MODDED TILE NO GROUND: {ItemName(item)} (createTile {tile.TileTypes.FirstOrDefault()})";
			case null when RecipeIndex.For(item).Count == 0:
				return $"UNOBTAINABLE (no source, no recipe): {ItemName(item)}";
			default:
				return null;
		}
	}

	static string ItemName(int item) =>
		$"{Lang.GetItemNameValue(item)}#{item}[{(item >= ItemID.Count && ContentSamples.ItemsByType.TryGetValue(item, out var s) ? s.ModItem?.Name : "vanilla")}]";

	static string BiomeKeysOf(IEnumerable<int> npcTypes)
	{
		var keys = new HashSet<string>();
		foreach (int npcType in npcTypes)
		{
			var entry = Main.BestiaryDB.FindEntryByNPCID(npcType);
			if (entry?.Info == null)
				continue;
			foreach (var element in entry.Info.OfType<Terraria.GameContent.Bestiary.SpawnConditionBestiaryInfoElement>())
				keys.Add(element.GetDisplayNameKey());
		}
		return string.Join("|", keys);
	}

	static Dictionary<string, Dictionary<string, object>> ReadEntries(Mod checklist)
	{
		try
		{
			return checklist.Call("GetBossInfoDictionary", ModContent.GetInstance<AutoTerraMod>(), "1.0")
				as Dictionary<string, Dictionary<string, object>>;
		}
		catch (Exception error)
		{
			BotDiagnostics.LogWorld($"BossChecklist GetBossInfoDictionary failed: {error.Message}");
			return null;
		}
	}
}
