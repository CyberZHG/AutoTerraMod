using System.Collections.Generic;
using System.Linq;
using AutoTerraMod.Common.Bots;
using AutoTerraMod.Common.Planning;
using Terraria;
using Terraria.ID;

namespace AutoTerraMod.Common.Bosses;

public static class DraedonArsenal
{
	const string CalamityMod = "CalamityMod";

	static readonly Dictionary<string, string> SummonSchematic = new()
	{
		["AstralChunk"] = "EncryptedSchematicPlanetoid",
		["Abombination"] = "EncryptedSchematicJungle"
	};

	static readonly Dictionary<string, int> itemCache = new();

	public static void Reset() => itemCache.Clear();

	public static int Gates(int summonItem)
	{
		if (!ModBosses.CalamityLoaded || summonItem <= 0)
			return 0;
		if (InternalName(summonItem) is not { } name || !SummonSchematic.TryGetValue(name, out var schematic))
			return 0;
		return GateUnmet(summonItem) ? FindItem(schematic) : 0;
	}

	static bool GateUnmet(int summonItem) =>
		RecipeIndex.For(summonItem).Any(recipe => recipe.Conditions.Any(Unmet));

	static bool Unmet(Condition condition)
	{
		try { return !condition.IsMet(); }
		catch { return false; }
	}

	public static PlanStep PlanUnlock(Bot bot, int schematic)
	{
		foreach (int part in Parts(schematic))
		{
			if (part <= 0)
				continue;
			var step = ProgressionPlanner.Obtain(bot, part, 1);
			if (step is BlockedStep)
				ReportBlocked(bot, part);
			if (step is not IdleStep)
				return step;
		}
		ReportReady(bot, schematic);
		return PlanStep.Blocked;
	}

	static IEnumerable<int> Parts(int schematic)
	{
		yield return FindItem("CodebreakerBase");
		yield return FindItem("DecryptionComputer");
		yield return FindItem("PowerCellFactoryItem");
		yield return schematic;
	}

	public static IEnumerable<int> LabParts(int summonItem)
	{
		int schematic = Gates(summonItem);
		return schematic > 0 ? Parts(schematic) : Enumerable.Empty<int>();
	}

	static readonly Dictionary<int, uint> blockedLogged = new();

	static void ReportBlocked(Bot bot, int part)
	{
		if (blockedLogged.TryGetValue(bot.FactionId, out uint at) && Main.GameUpdateCount - at < 1800)
			return;
		blockedLogged[bot.FactionId] = Main.GameUpdateCount;
		foreach (var recipe in RecipeIndex.For(part))
		{
			string resolved = string.Join(" ", recipe.requiredItem.Select(ri => $"{Lang.GetItemNameValue(ri.type)}->{ProgressionPlanner.Obtain(bot, ri.type, ri.stack).GetType().Name}"));
			string counts = string.Join(" ", recipe.requiredItem.Select(ri => $"{Lang.GetItemNameValue(ri.type)}:have{Inventory.Count(bot.Avatar, ri.type)}/store{Building.BaseStorage.Count(bot.Faction, ri.type)}/need{ri.stack}"));
			string stations = string.Join(",", recipe.requiredTile.Where(t => t >= 0).Select(t => $"{t}:reach{Stations.IsReachableStation(bot.Faction, t, bot.CenterTile)}"));
			string conds = string.Join("|", recipe.Conditions.Select(c => $"{c.Description.Value}:met{c.IsMet()}"));
			BotDiagnostics.Log(bot, $"DRAEDON blocked on {Lang.GetItemNameValue(part)}: afield={Building.Outpost.IsAfield(bot)} conds=[{conds}] stations=[{stations}] resolved=[{resolved}] items=[{counts}]");
		}
	}

	const uint ReadyLogTicks = 10 * 3600;
	static readonly Dictionary<int, uint> readyLogged = new();

	static void ReportReady(Bot bot, int schematic)
	{
		if (readyLogged.TryGetValue(bot.FactionId, out uint at) && Main.GameUpdateCount - at < ReadyLogTicks)
			return;
		readyLogged[bot.FactionId] = Main.GameUpdateCount;
		BotDiagnostics.Log(bot, $"Draedon lab parts gathered for {Lang.GetItemNameValue(schematic)}; decryption not yet implemented");
	}

	static string InternalName(int itemType) =>
		ContentSamples.ItemsByType.TryGetValue(itemType, out var sample) && sample.ModItem is { } mod && mod.Mod.Name == CalamityMod
			? mod.Name : null;

	static int FindItem(string internalName)
	{
		if (itemCache.TryGetValue(internalName, out int cached))
			return cached;
		int found = -1;
		foreach (var (type, sample) in ContentSamples.ItemsByType)
			if (type >= ItemID.Count && sample.ModItem is { } mod && mod.Mod.Name == CalamityMod && mod.Name == internalName)
			{
				found = type;
				break;
			}
		return itemCache[internalName] = found;
	}
}
