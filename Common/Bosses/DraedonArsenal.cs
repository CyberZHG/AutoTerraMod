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
