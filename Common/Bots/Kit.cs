using System.Collections.Generic;
using System.Linq;
using AutoTerraMod.Common.Bosses;
using AutoTerraMod.Common.Building;
using AutoTerraMod.Common.Planning;
using Terraria;
using Terraria.ID;

namespace AutoTerraMod.Common.Bots;

public static class Kit
{
	public const int TorchReserve = 30;
	const int RopeReserve = 60;
	const int PlatformReserve = 20;

	static readonly Dictionary<int, int> ConsumableReserve = new()
	{
		[ItemID.IronskinPotion] = 5,
		[ItemID.RegenerationPotion] = 5,
		[ItemID.InfernoPotion] = 5,
	};

	const int FurnitureCap = 5;
	const int PotionCap = 100;
	const int BuildingCap = 999;
	const int ExplosiveCap = 300;
	const int MiscCap = 200;

	static int CapOf(Item item)
	{
		if (item.IsACoin || item.maxStack <= 1)
			return int.MaxValue;
		if (item.potion && item.healLife > 0 || item.healMana > 0)
			return PotionCap;
		if (item.ammo > 0 || item.createWall > 0)
			return BuildingCap;
		if (item.createTile >= 0)
			return TileID.Sets.Torch[item.createTile] || Main.tileRope[item.createTile] || !Main.tileFrameImportant[item.createTile] ? BuildingCap : FurnitureCap;
		if (Explosives.IsExplosive(item))
			return ExplosiveCap;
		return item.consumable || item.material ? MiscCap : FurnitureCap;
	}

	public static IEnumerable<(Item item, int surplus)> Surplus(Bot bot)
	{
		var planned = bot.Brain.PlannedItemTypes;
		var toStore = ItemsToStore(bot).ToHashSet();
		foreach (var group in Inventory.Items(bot.Avatar).Where(item => !toStore.Contains(item) && !planned.Contains(item.type)).GroupBy(item => item.type))
		{
			int cap = CapOf(group.First());
			int total = group.Sum(item => item.stack);
			if (total <= cap)
				continue;
			int excess = total - cap;
			foreach (var item in group.OrderBy(item => item.stack))
			{
				if (excess <= 0)
					break;
				int take = System.Math.Min(excess, item.stack);
				excess -= take;
				yield return (item, take);
			}
		}
	}

	public static List<Item> ItemsToStore(Bot bot)
	{
		var avatar = bot.Avatar;
		var essentials = new HashSet<Item>
		{
			bot.Hands.BestPickaxe,
			bot.Hands.BestAxe,
			bot.Hands.BestWeapon(),
			BackupMelee(bot),
			BestOfKind(bot, GearKind.RangedWeapon),
			BestOfKind(bot, GearKind.MagicWeapon),
			BestOfKind(bot, GearKind.SummonWeapon),
			Inventory.Items(avatar).Where(item => Equipment.PowerOf(item, GearKind.Hook) > 0).MaxBy(item => Equipment.PowerOf(item, GearKind.Hook))
		};
		var plannedTypes = bot.Brain.PlannedItemTypes;
		bool bridgeKit = BridgeKitGoal.Gathering(bot);
		int ammoType = Inventory.Items(avatar).Where(BotHands.IsRangedWeapon).Select(weapon => weapon.useAmmo).FirstOrDefault();
		var keptByReserve = new Dictionary<int, int>();
		var keptConsumables = new Dictionary<int, int>();
		int ammoKept = 0;
		var fixtures = Inventory.Items(avatar).Where(IsFixture).GroupBy(FixtureKind).Select(group => group.MaxBy(item => item.stack)).ToHashSet();
		bool roomy = Inventory.UsedSlots(avatar) <= Inventory.MainSlots - HobbyFreeSlots;
		bool summoner = BossGoal.IsSummoner(bot);
		var recall = Tasks.BotTask.KeptRecall(avatar);
		var toStore = new List<Item>();
		foreach (var item in Inventory.Items(avatar).ToList())
		{
			bool keep = essentials.Contains(item)
				|| item.IsACoin
				|| (item.potion && item.healLife > 0)
				|| Junk.IsBossSummon(item) && (summoner || item.questItem)
				|| summoner && BossPrep.IsSummonMaterial(bot, item.type)
				|| (StatBoosters.IsBooster(item.type) && StatBoosters.KeepsForSelf(bot, item.type))
				|| (ammoType > 0 && item.ammo == ammoType && WithinAmmoReserve(item, ref ammoKept))
				|| plannedTypes.Contains(item.type)
				|| bot.RecentlyWithdrew(item.type)
				|| bridgeKit && BridgeKitGoal.IsKitItem(item)
				|| item.type == ItemID.TeleportationPotion
				|| item.type == ItemID.TempleKey
				|| item == recall
				|| Explosives.IsExplosive(item)
				|| fixtures.Contains(item)
				|| Tasks.DecorateTask.IsWantedDecor(bot, item)
				|| roomy && Tasks.NaturalistTask.StudiesCritters(bot) && item.makeNPC > 0
				|| roomy && (Tasks.CollectorTask.CollectsArmor(bot) && (item.type == ItemID.Mannequin || !item.vanity && (item.headSlot >= 0 || item.bodySlot >= 0 || item.legSlot >= 0)))
				|| WithinReserve(item, keptByReserve)
				|| WithinConsumableReserve(item, keptConsumables);
			if (!keep || IsSurplusTreasure(bot, item))
				toStore.Add(item);
		}
		return toStore;
	}

	const int HotbarSlots = 10;
	const int HobbyFreeSlots = 12;

	static bool IsFixture(Item item) => Tasks.CraftTask.IsPortableStation(item) || Outpost.IsBed(item) || Outpost.IsDoor(item) || Outpost.IsHouseWall(item);

	static int FixtureKind(Item item) => item.createTile >= 0 ? item.createTile : -item.createWall;

	static Item BackupMelee(Bot bot) => BestOfKind(bot, GearKind.MeleeWeapon);

	static Item BestOfKind(Bot bot, GearKind kind) =>
		Inventory.Items(bot.Avatar).Where(item => Equipment.PowerOf(item, kind) > 0).MaxBy(item => Equipment.PowerOf(item, kind));

	public static void ArrangeHotbar(Bot bot)
	{
		var avatar = bot.Avatar;
		var bag = Inventory.Items(avatar);
		var wanted = new List<Item>
		{
			bot.Hands.BestPickaxe,
			bot.Hands.BestWeapon(),
			BackupMelee(bot),
			bot.Hands.BestAxe,
			bot.Hands.BestHammer,
			bag.FirstOrDefault(item => item.createTile >= 0 && TileID.Sets.Torch[item.createTile]),
			bag.FirstOrDefault(item => item.buffType > 0 && Main.lightPet[item.buffType]),
			bag.FirstOrDefault(item => item.buffType > 0 && Main.vanityPet[item.buffType]),
			bag.Where(item => item.potion && item.healLife > 0).MaxBy(item => item.healLife),
			bag.FirstOrDefault(item => item.type is ItemID.Rope or ItemID.WebRope)
		};
		int hotbar = 0;
		foreach (var item in wanted.Where(item => item != null && !item.IsAir).Distinct())
		{
			if (hotbar >= HotbarSlots)
				break;
			int slot = Inventory.FindSlot(avatar, item);
			if (slot < 0 || slot >= Inventory.MainSlotCount)
				continue;
			if (slot != hotbar)
				Utils.Swap(ref avatar.inventory[slot], ref avatar.inventory[hotbar]);
			hotbar++;
		}
	}

	public static bool IsSurplusTreasure(Bot bot, Item item)
	{
		if (bot.Brain.PlannedItemTypes.Contains(item.type))
			return false;
		if (Tasks.OpportunisticMineTask.GemDrops.ContainsValue(item.type))
			return Equipment.BestPower(bot.Avatar, GearKind.Hook) > 0;
		if (item.createTile < 0 || !Tasks.OpportunisticMineTask.OreTiers.TryGetValue(item.createTile, out int tier))
			return false;
		return tier < Tasks.OpportunisticMineTask.PickTier(bot.Hands.BestPickaxe?.pick ?? 0);
	}

	public static bool CarriesSurplusTreasure(Bot bot)
	{
		foreach (var item in Inventory.Items(bot.Avatar))
		{
			if (IsSurplusTreasure(bot, item))
				return true;
		}
		return false;
	}

	const int AmmoReserve = 400;

	static bool WithinAmmoReserve(Item item, ref int kept)
	{
		if (kept >= AmmoReserve)
			return false;
		kept += item.stack;
		return true;
	}

	static bool WithinReserve(Item item, Dictionary<int, int> keptByReserve)
	{
		int reserve = ReserveFor(item);
		if (reserve <= 0)
			return false;
		int category = item.createTile;
		keptByReserve.TryGetValue(category, out int kept);
		if (kept >= reserve)
			return false;
		keptByReserve[category] = kept + item.stack;
		return true;
	}

	static bool WithinConsumableReserve(Item item, Dictionary<int, int> kept)
	{
		if (!ConsumableReserve.TryGetValue(item.type, out int reserve))
			return false;
		kept.TryGetValue(item.type, out int have);
		if (have >= reserve)
			return false;
		kept[item.type] = have + item.stack;
		return true;
	}

	static int ReserveFor(Item item)
	{
		if (item.createTile < 0)
			return 0;
		if (TileID.Sets.Torch[item.createTile])
			return TorchReserve;
		if (Main.tileRope[item.createTile])
			return RopeReserve;
		if (TileID.Sets.Platforms[item.createTile])
			return PlatformReserve;
		return 0;
	}

	public static HashSet<int> ComputePlannedItemTypes(Bot bot)
	{
		var types = new HashSet<int>(ProgressionPlanner.ChainItems);
		switch (bot.Brain.Plan)
		{
			case GatherStep gather:
				types.Add(gather.ItemType);
				break;
			case WithdrawStep withdraw:
				types.Add(withdraw.ItemType);
				break;
			case DeliverStep deliver:
				types.Add(deliver.ItemType);
				break;
			case PlaceStationStep place:
				types.Add(place.ItemType);
				break;
			case CraftStep craft:
				foreach (var required in craft.Recipe.requiredItem)
					types.UnionWith(RecipeIndex.AcceptedTypes(craft.Recipe, required));
				break;
		}
		if (BossGoal.IsSummoner(bot))
		{
			foreach (int labItem in DraedonArsenal.ActiveLabItems(bot))
				types.Add(labItem);
			types.UnionWith(BossPrep.Materials(bot));
		}
		else if (DraedonArsenal.NeededShopMaterial(bot) is { } labMat)
			types.Add(labMat.itemType);
		if (bot.Faction.HouseDesign != null && HouseInspector.IsDesignatedBuilder(bot))
		{
			var materials = HouseInspector.MaterialsFor(bot.Faction);
			types.Add(materials.BlockItem);
			types.Add(materials.WallItem);
		}
		return types;
	}
}
