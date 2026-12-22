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

	const int BaseRadiusTiles = 220;
	const int FactoryTarget = 10;

	public static int FindItemPublic(string internalName) => FindItem(internalName);

	public static System.Collections.Generic.IEnumerable<int> ActiveLabItems(Bot bot)
	{
		if (!Decrypting(bot))
			yield break;
		int cell = FindItem("DraedonPowerCell");
		int factory = FindItem("PowerCellFactoryItem");
		if (cell > 0)
			yield return cell;
		if (factory > 0)
			yield return factory;
	}

	public static bool Decrypting(Bot bot) =>
		ModBosses.CalamityLoaded && DraedonMachines.Available
		&& DraedonMachines.CodebreakerNear(bot.Faction.BaseTile, BaseRadiusTiles) is { ContainsDecryptionComputer: true } cb
		&& cb.HeldSchematicID != 0;

	public static (int itemType, int amount)? NeededShopMaterial(Bot bot)
	{
		if (!Decrypting(bot))
			return null;
		if (DraedonMachines.CodebreakerNear(bot.Faction.BaseTile, BaseRadiusTiles) is not { ContainsSensorArray: false })
			return null;
		int sensor = FindItem("LongRangedSensorArray");
		if (sensor <= 0)
			return null;
		int need = RecipeIndex.For(sensor).SelectMany(r => r.requiredItem).Where(ri => ri.type == ItemID.Wire).Select(ri => ri.stack).DefaultIfEmpty(0).Max();
		if (need <= 0)
			return null;
		int have = Building.BaseStorage.Count(bot.Faction, ItemID.Wire) + Inventory.Count(bot.Avatar, ItemID.Wire);
		return need > have ? (ItemID.Wire, need - have) : null;
	}

	public static int CellCost(int schematic)
	{
		if (schematic == FindItem("EncryptedSchematicJungle"))
			return 950;
		if (schematic == FindItem("EncryptedSchematicHell"))
			return 1750;
		return 500;
	}

	public static PlanStep PlanUnlock(Bot bot, int schematic)
	{
		if (!DraedonMachines.Available)
			return PlanStep.Blocked;
		int schematicID = DraedonMachines.SchematicID(schematic);
		var baseTile = bot.Faction.BaseTile;

		if (DraedonMachines.CodebreakerNear(baseTile, BaseRadiusTiles) is not { } cb)
			return ObtainOr(bot, FindItem("CodebreakerBase"), null);

		if (!cb.ContainsDecryptionComputer)
			return ObtainOr(bot, FindItem("DecryptionComputer"), schematic);

		if (!cb.ContainsSensorArray)
			return ObtainOr(bot, FindItem("LongRangedSensorArray"), schematic);

		if (cb.HeldSchematicID != schematicID)
			return ObtainOr(bot, schematic, schematic);

		if (cb.DecryptionCountdown > 0)
			return PlanStep.Idle;

		int cost = cb.DecryptionCellCost > 0 ? cb.DecryptionCellCost : CellCost(schematic);
		if (cb.InputtedCellCount >= cost)
			return cb.CanDecrypt() ? new DraedonStep(schematic) : PlanStep.Blocked;

		int factoryItem = FindItem("PowerCellFactoryItem");
		int factoryCount = DraedonMachines.FactoriesNear(baseTile, BaseRadiusTiles).Count();
		if (factoryCount < FactoryTarget)
		{
			if (Inventory.Count(bot.Avatar, factoryItem) > 0)
				return new PlaceStationStep(factoryItem);
			if (Building.BaseStorage.Count(bot.Faction, factoryItem) > 0)
				return new WithdrawStep(factoryItem, 1);
		}

		int cell = FindItem("DraedonPowerCell");
		int collectable = DraedonMachines.FactoriesNear(baseTile, BaseRadiusTiles).Sum(f => f.CellStack)
			+ Inventory.Count(bot.Avatar, cell) + Building.BaseStorage.Count(bot.Faction, cell);
		if (collectable > 0)
			return new DraedonStep(schematic);

		if (factoryCount < FactoryTarget)
			return ObtainOr(bot, factoryItem, null);

		ReportWaiting(bot, schematic, cb.InputtedCellCount, cost);
		return PlanStep.Idle;
	}

	static PlanStep ObtainOr(Bot bot, int item, int? schematic)
	{
		if (item <= 0)
			return PlanStep.Blocked;
		var step = ProgressionPlanner.Obtain(bot, item, 1);
		if (step is BlockedStep)
			ReportBlocked(bot, item);
		if (step is not IdleStep)
			return step;
		return schematic is int s ? new DraedonStep(s) : new PlaceStationStep(item);
	}

	static IEnumerable<int> Parts(int schematic)
	{
		yield return FindItem("CodebreakerBase");
		yield return FindItem("DecryptionComputer");
		yield return FindItem("LongRangedSensorArray");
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

	const uint ReadyLogTicks = 1800;
	static readonly Dictionary<int, uint> readyLogged = new();

	static readonly Dictionary<int, uint> summonLogged = new();

	public static void ReportSummon(Bot bot, int summonItem, PlanStep obtain, int schematic)
	{
		if (!BotDiagnostics.Enabled || InternalName(summonItem) is not { } name || !SummonSchematic.ContainsKey(name))
			return;
		int key = bot.FactionId * 100000 + summonItem;
		if (summonLogged.TryGetValue(key, out uint at) && Main.GameUpdateCount - at < 600)
			return;
		summonLogged[key] = Main.GameUpdateCount;
		string recipes = string.Join(" ; ", RecipeIndex.For(summonItem).Select(r =>
			"tiles=[" + string.Join(",", r.requiredTile.Where(t => t >= 0).Select(t => $"{t}:reach{Stations.IsReachableStation(bot.Faction, t, bot.CenterTile)}:base{Stations.BaseHas(bot.Faction, t)}")) + "] "
			+ "conds=[" + string.Join("|", r.Conditions.Select(c => $"{c.Description.Value}:met{c.IsMet()}")) + "] items=["
			+ string.Join(",", r.requiredItem.Select(ri => $"{Lang.GetItemNameValue(ri.type)}x{ri.stack}:have{Inventory.Count(bot.Avatar, ri.type)}/store{Building.BaseStorage.Count(bot.Faction, ri.type)}->{ProgressionPlanner.Obtain(bot, ri.type, ri.stack).GetType().Name}")) + "]"));
		BotDiagnostics.Log(bot, $"SUMMON {Lang.GetItemNameValue(summonItem)}: obtain={obtain.GetType().Name} gate={schematic} T2={DraedonMachines.TierUnlocked(2)} {recipes}");
	}

	static void ReportWaiting(Bot bot, int schematic, int cells, int cost)
	{
		if (readyLogged.TryGetValue(bot.FactionId, out uint at) && Main.GameUpdateCount - at < ReadyLogTicks)
			return;
		readyLogged[bot.FactionId] = Main.GameUpdateCount;
		int factories = DraedonMachines.FactoriesNear(bot.Faction.BaseTile, BaseRadiusTiles).Count();
		BotDiagnostics.Log(bot, $"decrypting {Lang.GetItemNameValue(schematic)}: {cells}/{cost} power cells from {factories} factories");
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
