using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerraMod.Common.Bots;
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

	public override void OnWorldUnload() => BossCatalog.ResetModChallenges();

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
		var spine = new List<(float progression, Func<bool> ready)>();
		foreach (var entry in entries.Values)
		{
			if (entry.GetValueOrDefault("isBoss") is not true)
				continue;
			if (entry.GetValueOrDefault("npcIDs") is not List<int> { Count: > 0 } npcIDs)
				continue;
			if (SpineGates.TryGetValue(npcIDs[0], out var gate))
				spine.Add((Convert.ToSingle(entry.GetValueOrDefault("progression") ?? 0f), gate));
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
			var tier = TierGate(boss.progression, spine);
			Func<bool> unlocked = () => (tier == null || tier()) && (earlier == null || earlier());
			BossCatalog.AddModChallenge(new BossChallenge(boss.boss, boss.parts, boss.downed, false, 0f,
				new BossTrigger[] { new SummonItemTrigger(boss.summon) }, unlocked));
			previous = boss.downed;
			ModBossCount++;
		}
		BotDiagnostics.LogWorld($"added {ModBossCount} modded bosses from BossChecklist (Calamity={CalamityLoaded}): "
			+ string.Join(", ", bosses.Select(boss => $"{Lang.GetNPCNameValue(boss.boss)}@{boss.progression:0.00}")));
	}

	static Func<bool> TierGate(float progression, List<(float progression, Func<bool> ready)> spine)
	{
		Func<bool> gate = null;
		foreach (var checkpoint in spine)
		{
			if (checkpoint.progression > progression + 0.001f)
				break;
			gate = checkpoint.ready;
		}
		return gate;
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
