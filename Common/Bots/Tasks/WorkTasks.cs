using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerraMod.Common.Building;
using AutoTerraMod.Common.Planning;
using AutoTerraMod.Common.Systems;
using AutoTerraMod.Common.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace AutoTerraMod.Common.Bots.Tasks;

public sealed class CraftTask : BotTask
{
	const int CraftDelayTicks = 20;
	const float BaseArrivalRadius = 16f * 2f;
	const float StationArrivalRadius = 16f * 3f;
	const float StationStandRadius = 12f;
	const float RecallTripDistance = 16f * 120f;
	const int RecallAfterWorkTicks = 600;

	int craftTimer;

	public CraftTask(Bot bot) : base(bot) { }

	public override string NameKey => Bot.Brain.Plan is PlaceStationStep ? "PlaceStation" : "Craft";

	public override float Evaluate()
	{
		switch (Bot.Brain.Plan)
		{
			case CraftStep craft:
				Detail = craft.Recipe.createItem.Name;
				break;
			case PlaceStationStep place:
				Detail = Lang.GetItemNameValue(place.ItemType);
				break;
			default:
				return 0f;
		}
		return 55f + Traits.Building * 25f;
	}

	public override void Start()
	{
		base.Start();
		craftTimer = 0;
	}

	public override void Tick()
	{
		switch (Bot.Brain.Plan)
		{
			case CraftStep craft:
				TickCraft(craft.Recipe);
				break;
			case PlaceStationStep place:
				TickPlace(place.ItemType);
				break;
			default:
				IsFinished = true;
				break;
		}
	}

	bool AtBase => Vector2.Distance(Bot.Center, Bot.Faction.BaseCenter) < BaseArrivalRadius + 8f;

	void TickCraft(Recipe recipe)
	{
		Avatar.AdjTiles();
		int missingStation = recipe.requiredTile.FirstOrDefault(tile => !Avatar.adjTile[tile], -1);
		if (missingStation >= 0)
		{
			bool stationUnreachable = Main.GameUpdateCount - stationStuckAt < StationStuckMemoryTicks;
			if ((stationUnreachable || FarFromStation(missingStation)) && SetUpPortableStation(missingStation, PortableDepth))
				return;
			WalkToStation(missingStation);
			return;
		}
		if (ProgressionPlanner.NeedsWater(recipe) && !WaterFinder.IsNearWater(Bot.CenterTile))
		{
			WalkToWater();
			return;
		}
		if (ProgressionPlanner.NeedsHoney(recipe) && !WaterFinder.IsNearHoney(Bot.CenterTile))
		{
			WalkToHoney();
			return;
		}
		Bot.Motor.Stop();
		Equipment.UnequipIngredients(Avatar, recipe);
		if (!Crafting.HasIngredients(Avatar, recipe))
		{
			BotDiagnostics.Log(Bot, $"missing ingredients for {recipe.createItem.Name}");
			IsFinished = true;
			return;
		}
		if (++craftTimer < CraftDelayTicks)
			return;
		int crafted = 0;
		int batch = IsBulk(recipe.createItem) ? BulkCraftBatch : 1;
		while (crafted < batch && Crafting.HasIngredients(Avatar, recipe) && (crafted == 0 || Inventory.HasRoomFor(Avatar, recipe.createItem)) && Crafting.TryCraft(Avatar, recipe))
			crafted++;
		if (crafted > 0)
		{
			Bot.Watchdog.RecordProgress();
			Accomplished = true;
		}
		BotDiagnostics.Log(Bot, crafted > 1 ? $"crafted {recipe.createItem.Name} x{crafted}" : $"crafted {recipe.createItem.Name}");
		PackUpPortableStations();
		IsFinished = true;
	}

	const int BulkCraftBatch = 10;
	const int BulkStack = 99;

	static bool IsBulk(Item item) => item.maxStack >= BulkStack && item.damage <= 0 && !item.accessory && item.pick <= 0 && item.axe <= 0 && item.hammer <= 0 && (item.createTile < 0 || Main.tileSolid[item.createTile] && !Main.tileFrameImportant[item.createTile]);

	const float PortableStationDistance = 16f * 40f;
	const int PortableDepth = 3;

	static readonly HashSet<int> PortableStationTiles = new()
	{
		TileID.WorkBenches, TileID.Furnaces, TileID.Anvils, TileID.Hellforge, TileID.MythrilAnvil, TileID.AdamantiteForge, TileID.Sawmill, TileID.Loom
	};

	public static bool IsPortableStation(Item item) => item.createTile >= 0 && PortableStationTiles.Contains(item.createTile);

	public static bool IsPortableStationTile(int tileType) => PortableStationTiles.Contains(tileType);

	readonly List<(Point tile, int itemType)> placedStations = new();

	bool FarFromStation(int stationTile)
	{
		if (!PortableStationTiles.Contains(stationTile))
			return false;
		var station = Stations.LocateAnywhere(Bot.Faction, stationTile, Bot.CenterTile);
		return station is not Point found || Vector2.Distance(Bot.Center, found.ToWorldCoordinates()) > PortableStationDistance;
	}

	bool SetUpPortableStation(int stationTile, int depth)
	{
		var carried = Inventory.Items(Avatar).FirstOrDefault(item => item.createTile == stationTile);
		if (carried != null)
			return PlaceNearby(carried, stationTile);
		if (depth <= 0)
			return false;
		foreach (int itemType in Stations.ItemsPlacing(stationTile))
		{
			foreach (var recipe in RecipeIndex.For(itemType))
			{
				if (!Crafting.HasIngredients(Avatar, recipe))
					continue;
				int missing = recipe.requiredTile.FirstOrDefault(tile => !Avatar.adjTile[tile], -1);
				if (missing < 0)
				{
					Crafting.TryCraft(Avatar, recipe);
					BotDiagnostics.Log(Bot, $"crafted a portable {recipe.createItem.Name}");
					return true;
				}
				if (PortableStationTiles.Contains(missing) && SetUpPortableStation(missing, depth - 1))
					return true;
			}
		}
		return false;
	}

	bool PlaceNearby(Item station, int stationTile)
	{
		var feet = Navigation.PathFinder.FeetOf(Bot.Npc);
		string name = station.Name;
		int itemType = station.type;
		foreach (int dx in new[] { 2, -3, 3, -4, 1, -2, 4, -5, 5, -6 })
		{
			for (int dy = 0; dy >= -3; dy--)
			{
				var spot = new Point(feet.X + dx, feet.Y + dy);
				if (!Bot.Hands.CanReach(station, spot) || !Bot.Hands.Place(station, spot))
					continue;
				if (FindPlaced(spot, stationTile) is Point placed)
					placedStations.Add((placed, itemType));
				Avatar.AdjTiles();
				BotDiagnostics.Log(Bot, $"set up a portable {name} at {spot}");
				return true;
			}
		}
		if (CarveNiche(feet))
			return true;
		if (lastNoSpot != feet)
			BotDiagnostics.Log(Bot, $"no spot to set up a portable {name} near {feet}");
		lastNoSpot = feet;
		return false;
	}

	Point? lastNoSpot;

	bool CarveNiche(Point feet)
	{
		foreach (int dx in new[] { 2, -3, 3, -4 })
		{
			var left = new Point(feet.X + dx, feet.Y);
			var right = new Point(left.X + 1, left.Y);
			if (!TileQuery.IsSolid(left.X, left.Y + 1) || !TileQuery.IsSolid(right.X, right.Y + 1))
				continue;
			var blocking = new[] { left, right }.Where(TileQuery.HasTile).ToList();
			if (blocking.Count == 0 || blocking.Any(tile => Building.HouseInspector.IsProtected(tile.X, tile.Y) || !WorldGen.CanKillTile(tile.X, tile.Y)))
				continue;
			if (Bot.Hands.Dig(blocking[0]) is ToolResult.Working or ToolResult.Done)
				return true;
		}
		return false;
	}

	static Point? FindPlaced(Point near, int tileType)
	{
		for (int x = near.X - 2; x <= near.X + 2; x++)
		{
			for (int y = near.Y - 2; y <= near.Y + 1; y++)
			{
				if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == tileType)
					return new Point(x, y);
			}
		}
		return null;
	}

	void PackUpPortableStations()
	{
		foreach (var (tile, itemType) in placedStations)
		{
			if (!Main.tile[tile.X, tile.Y].HasTile || !PortableStationTiles.Contains(Main.tile[tile.X, tile.Y].TileType))
				continue;
			WorldGen.KillTile(tile.X, tile.Y);
			Bot.Hands.PickUpDropNear(tile, item => item.type == itemType);
		}
		placedStations.Clear();
	}

	public override void Stop()
	{
		PackUpPortableStations();
		base.Stop();
	}

	void WalkToHoney()
	{
		if (WaterFinder.NearestHoney(Bot.CenterTile) is not Point pool)
		{
			BotDiagnostics.Log(Bot, "no honey found");
			IsFinished = true;
			return;
		}
		if (!TravelOrTunnel(pool.ToWorldCoordinates(), StationArrivalRadius))
		{
			BotDiagnostics.Log(Bot, $"stuck walking to honey at {pool}");
			WaterFinder.MarkHoneyUnreachable(pool);
			IsFinished = true;
		}
	}

	void WalkToWater()
	{
		if (WaterFinder.NearestShore(Bot.Faction.BaseTile) is not Point shore)
		{
			BotDiagnostics.Log(Bot, "no water found near base");
			IsFinished = true;
			return;
		}
		if (!TravelOrTunnel(shore.ToWorldCoordinates(), StationArrivalRadius))
		{
			WaterFinder.MarkWaterUnreachable(shore);
			BotDiagnostics.Log(Bot, $"water at {shore} unreachable; will not force water potions");
			IsFinished = true;
		}
	}

	const uint StationStuckMemoryTicks = 1800;
	uint stationStuckAt;

	bool MoveAndCheckStuck(Vector2 target)
	{
		Bot.Motor.MoveTo(target, StationStandRadius);
		return Bot.Motor.IsStuck;
	}

		void WalkToStation(int stationTile)
	{
		var location = Stations.LocateAnywhere(Bot.Faction, stationTile, Bot.CenterTile);
		if (location is not Point station)
		{
			BotDiagnostics.Log(Bot, $"station tile {stationTile} not found at base");
			Stations.Invalidate(Bot.Faction);
			IsFinished = true;
			return;
		}
		if (Vector2.Distance(Bot.Center, station.ToWorldCoordinates()) > RecallTripDistance && Bot.Hands.TicksSinceWork > RecallAfterWorkTicks && Bot.Faction.Settlement?.Contains(station.X, station.Y) != false && RecallReachesCamp() && RecallBringsCloser(station.ToWorldCoordinates()) && TryRecallToCamp())
			return;
		var standAt = World.Grounds.StandingSpotNear(station) is Point feet ? Navigation.PathFinder.BodyCenterAt(feet) : station.ToWorldCoordinates();
		bool remote = Bot.Faction.Settlement?.Contains(station.X, station.Y) != true;
		if (remote ? !TravelOrTunnel(standAt, StationStandRadius) : MoveAndCheckStuck(standAt))
		{
			BotDiagnostics.Log(Bot, $"stuck walking to station tile {stationTile} at {station}; motor: {Bot.Motor.Describe()}{World.TerrainDump.Around(Bot.CenterTile, 30, 12)}");
			stationStuckAt = Main.GameUpdateCount;
			if (Bot.Faction.Settlement is { } camp && camp.Contains(station.X, station.Y) && Bot.CenterTile.Y > camp.Floor)
				Bot.Watchdog.RequestEscape();
			IsFinished = true;
		}
	}

	const int FootprintWidth = 3;

	bool FlattenFloors(Item item)
	{
		bool changed = false;
		foreach (var spot in Stations.PlacementSpots(Bot.Faction, item))
		{
			for (int dx = 0; dx < FootprintWidth; dx++)
			{
				var floor = Main.tile[spot.X + dx, spot.Y + 1];
				if (!floor.HasTile || !floor.IsHalfBlock && floor.Slope == SlopeType.Solid || !Main.tileSolid[floor.TileType] || Main.tileSolidTop[floor.TileType])
					continue;
				floor.IsHalfBlock = false;
				floor.Slope = SlopeType.Solid;
				WorldGen.SquareTileFrame(spot.X + dx, spot.Y + 1);
				changed = true;
			}
		}
		return changed;
	}

	Point? GraveOnSpot(Item item)
	{
		if (Bot.Hands.BestPickaxe == null)
			return null;
		foreach (var spot in Stations.PlacementSpots(Bot.Faction, item))
		{
			for (int dx = 0; dx <= 1; dx++)
			{
				for (int dy = -1; dy <= 0; dy++)
				{
					var tile = Main.tile[spot.X + dx, spot.Y + dy];
					if (tile.HasTile && tile.TileType is TileID.Tombstones or TileID.Banners)
						return new Point(spot.X + dx, spot.Y + dy);
				}
			}
		}
		return null;
	}

	const float NearSpotPixels = 16f * 40f;
	const uint FailedSpotTicks = 7200;
	static readonly Dictionary<Point, uint> failedSpots = new();

	static bool Usable(Point spot) => !failedSpots.TryGetValue(spot, out uint at) || Main.GameUpdateCount - at >= FailedSpotTicks;

	void ForgetSpot(Point spot, string itemName)
	{
		if (failedSpots.Count > 256)
			failedSpots.Clear();
		failedSpots[spot] = Main.GameUpdateCount;
		BotDiagnostics.Log(Bot, $"cannot reach {spot} to place {itemName}; trying another spot");
	}

		const float DoorReach = 16f * 5f;

	Point? DoorOnSpot(Item item)
	{
		foreach (var spot in Stations.PlacementSpots(Bot.Faction, item))
		{
			if (!OnGround(spot))
				continue;
			for (int dx = 0; dx <= 1; dx++)
				for (int dy = -1; dy <= 0; dy++)
					if (TileQuery.TypeAt(new Point(spot.X + dx, spot.Y + dy)) == TileID.OpenDoor)
						return new Point(spot.X + dx, spot.Y + dy);
		}
		return null;
	}

	static bool OnGround(Point spot) =>
		World.TileQuery.IsSolid(spot.X, spot.Y + 1) && !Main.tileFrameImportant[Main.tile[spot.X, spot.Y + 1].TileType]
		|| Main.tile[spot.X, spot.Y + 1].HasTile && Main.tileTable[Main.tile[spot.X, spot.Y + 1].TileType]
		|| World.TileQuery.IsPlatform(spot.X, spot.Y + 1);

	void TickPlace(int itemType)
	{
		var item = Inventory.Items(Avatar).FirstOrDefault(candidate => candidate.type == itemType);
		if (item == null)
		{
			IsFinished = true;
			return;
		}
		var spot = Stations.PlacementSpots(Bot.Faction, item).Cast<Point?>().FirstOrDefault(candidate => Usable(candidate.Value) && OnGround(candidate.Value) && Bot.Hands.CanPlaceAt(item, candidate.Value));
		if (spot == null && FlattenFloors(item))
			spot = Stations.PlacementSpots(Bot.Faction, item).Cast<Point?>().FirstOrDefault(candidate => Usable(candidate.Value) && OnGround(candidate.Value) && Bot.Hands.CanPlaceAt(item, candidate.Value));
		if (spot == null)
			spot = Stations.PlacementSpots(Bot.Faction, item).Cast<Point?>().FirstOrDefault(candidate => Usable(candidate.Value) && OnGround(candidate.Value) && Bot.Hands.CanPlaceClearingRopes(item, candidate.Value));
		if (spot == null && GraveOnSpot(item) is Point grave)
		{
			if (!Bot.Hands.CanReach(Bot.Hands.BestPickaxe, grave))
			{
				Bot.Motor.MoveTo(grave.ToWorldCoordinates(), BaseArrivalRadius);
				if (Bot.Motor.IsStuck)
					IsFinished = true;
				return;
			}
			Bot.Motor.Stop();
			if (Bot.Hands.Dig(grave) is ToolResult.Unbreakable or ToolResult.NoTool)
				IsFinished = true;
			return;
		}
		if (spot == null && DoorOnSpot(item) is Point door)
		{
			if (Vector2.Distance(Bot.Center, door.ToWorldCoordinates()) > DoorReach)
			{
				Bot.Motor.MoveTo(door.ToWorldCoordinates(), BaseArrivalRadius);
				if (Bot.Motor.IsStuck)
					IsFinished = true;
				return;
			}
			Bot.Motor.Stop();
			if (!WorldGen.CloseDoor(door.X, door.Y, true))
				IsFinished = true;
			return;
		}
		if (spot is not Point target)
		{
			BotDiagnostics.Log(Bot, $"no valid spot to place {item.Name} near base {Bot.Faction.BaseTile}");
			IsFinished = true;
			return;
		}
		if (!Bot.Hands.CanReach(item, target))
		{
			if (Vector2.Distance(Bot.Center, target.ToWorldCoordinates()) > NearSpotPixels)
			{
				if (!TravelOrTunnel(target.ToWorldCoordinates(), BaseArrivalRadius))
					IsFinished = true;
				return;
			}
			Bot.Motor.MoveTo(target.ToWorldCoordinates(), BaseArrivalRadius);
			if (Bot.Motor.IsStuck)
			{
				ForgetSpot(target, item.Name);
				IsFinished = true;
			}
			return;
		}
		Bot.Motor.Stop();
		string name = item.Name;
		if (!Bot.Hands.Ready)
			return;
		if (!Bot.Hands.Place(item, target))
		{
			failedSpots[target] = Main.GameUpdateCount;
			BotDiagnostics.Log(Bot, $"cannot place {name} at {target}; trying another spot");
			return;
		}
		Stations.Invalidate(Bot.Faction);
		BaseStorage.Reset();
		BotDiagnostics.Log(Bot, $"placed {name} at {target}");
		Accomplished = true;
		IsFinished = true;
	}
}

public sealed class GatherTask : BotTask
{
	const int KnowledgeSearchRadius = 400;
	const int SearchCooldownTicks = 30;
	const int ForgetUnreachableTicks = 3600;
	const int ProspectStepTiles = 20;
	const int ProspectDepthTiles = 40;
	const int TreeProspectTiles = 40;

	readonly HashSet<Point> unreachable = new();
	GatherStep step;
	Point? target;
	int prospectDirection = 1;
	Vector2? prospectTarget;
	readonly HashSet<Point> visitedCaves = new();
	int searchCooldown;
	uint unreachableClearedAt;

	public GatherTask(Bot bot) : base(bot) { }

	TileSource Tiles => (TileSource)step.Source;

	public override string NameKey => step?.Source is TileSource { IsTree: true } ? "Chop" : target == null ? "Prospect" : "Mine";

	public bool IsProspecting => target == null && step?.Source is TileSource { IsTree: false };

	public override float Evaluate()
	{
		if (Bot.Brain.Plan is not GatherStep { Source: TileSource tiles } gather || !Inventory.HasRoomForType(Avatar, gather.ItemType))
			return 0f;
		step = gather;
		Detail = $"{Lang.GetItemNameValue(gather.ItemType)} x{gather.Amount}";
		float affinity = tiles.IsTree ? Traits.Building : Traits.Mining;
		return 40f + affinity * 40f;
	}

	public override void Start()
	{
		base.Start();
		if (!TargetStillValid())
			target = null;
		prospectTarget = null;
		searchCooldown = 0;
		prospectDirection = Main.rand.NextBool() ? 1 : -1;
		prospectingSince.TryAdd(step.ItemType, Main.GameUpdateCount);
		if (!Tiles.IsTree && Main.rand.NextFloat() < TeleportChance && Shops.WithinShoppingTrip(Bot, Bot.Faction.BaseCenter))
			TryRandomTeleport();
	}

	const float TeleportChance = 0.3f;
	const float FarProspectPixels = 16f * 100f;

	public override void Tick()
	{
		if (Main.GameUpdateCount - unreachableClearedAt > ForgetUnreachableTicks)
		{
			unreachable.Clear();
			unreachableClearedAt = Main.GameUpdateCount;
		}
		if (!TargetStillValid() && --searchCooldown <= 0)
		{
			searchCooldown = SearchCooldownTicks;
			target = FindTarget();
		}
		if (target is not Point tile)
		{
			Prospect();
			return;
		}
		bool chopping = Tiles.IsTree && !TileQuery.IsExposedLivingWood(tile.X, tile.Y);
		bool cutting = !Tiles.IsTree && Main.tileCut[Math.Max(0, TileQuery.TypeAt(tile))];
		var tool = chopping ? Bot.Hands.BestAxe : cutting ? Bot.Hands.BestWeapon() ?? Bot.Hands.BestPickaxe : Bot.Hands.BestPickaxe;
		if (Tiles.Ground == Landmark.SulphurousSea && System.Environment.GetEnvironmentVariable("AUTOTERRA_ABYSSDIAG") == "1" && (Main.GameUpdateCount + (uint)Bot.Id * 17) % 120 == 0)
			BotDiagnostics.Log(Bot, $"ABYSSDIAG mine tile={tile} type={TileQuery.TypeAt(tile)} canReach={(tool != null && Bot.Hands.CanReach(tool, tile))} exposed={TileQuery.IsExposed(tile.X, tile.Y)} wet={Avatar.wet} abyssReach={InAbyssReach()} col={AbyssColumn()} feet={Bot.CenterTile} dist={(int)Vector2.Distance(Bot.Center, tile.ToWorldCoordinates()) / 16}");
		if (tool != null && Bot.Hands.CanReach(tool, tile))
		{
			Bot.Motor.Stop();
			Bot.Motor.Face(tile.ToWorldCoordinates());
			int tileType = TileQuery.TypeAt(tile);
			if (tileType < 0)
			{
				target = null;
				return;
			}
			var result = chopping ? Bot.Hands.Chop(tile)
				: Main.tileCut[tileType] ? Bot.Hands.Cut(tile)
				: Bot.Hands.Dig(tile);
			if (result is ToolResult.Unbreakable or ToolResult.NoTool && !Blast(tile))
				Abandon(tile);
			return;
		}
		if (!TileQuery.IsExposed(tile.X, tile.Y))
		{
			if (!(InAbyssReach() ? SwimTo(tile.ToWorldCoordinates(), 24f) : TravelOrTunnel(tile.ToWorldCoordinates(), 24f)))
				Abandon(tile);
			return;
		}
		Bot.Motor.MoveTo(tile.ToWorldCoordinates(), 24f);
		if (Bot.Motor.IsStuck)
			Abandon(tile);
	}

	bool Blast(Point tile) => Main.hardMode && TileQuery.TypeAt(tile) == TileID.Hellstone && (Bot.Hands.Explosives.IsFused || Bot.Hands.Explosives.Light(tile));

	bool TargetStillValid()
	{
		if (target is not Point tile || !Tiles.TileTypes.Contains(TileQuery.TypeAt(tile)) || !Tiles.Accepts(tile.X, tile.Y))
			return false;
		return !Tiles.IsTree || TileQuery.IsWoodSource(tile.X, tile.Y);
	}

	void Abandon(Point tile)
	{
		unreachable.Add(tile);
		target = null;
		Bot.Motor.Stop();
	}

	const int KnownCandidates = 8;

	Point? FindTarget()
	{
		var origin = Bot.CenterTile;
		var knowledge = BotWorldSystem.KnowledgeOf(Bot.Faction);
		// Scoria sits in the sulphurous sea, an ocean biome the ocean guard and biome-keeper would
		// otherwise shield from mining; allow those tiles for a sulphurous gather since the ore is the goal.
		bool sulphurGather = Tiles.Ground == Landmark.SulphurousSea;
		Func<int, int, bool> accept = Tiles.IsTree ? TileQuery.IsWoodSource : (x, y) => !HouseInspector.IsProtected(x, y) && (sulphurGather || !TileQuery.InOcean(x, y)) && Tiles.Accepts(x, y) && !Bot.Hands.IsReclaimable(new Point(x, y)) && (Tiles.OnSurface || sulphurGather || !BiomeKeeper.Protects(x, y));
		var visible = WorldScan.NearestVisibleTile(origin, Tiles.TileTypes, accept, unreachable, knowledge);
		if (visible != null)
			return visible;
		var rejected = new HashSet<Point>(unreachable);
		for (int attempt = 0; attempt < KnownCandidates; attempt++)
		{
			if (knowledge.NearestKnown(origin, Tiles.TileTypes, rejected, KnowledgeSearchRadius) is not Point tile)
				break;
			if (accept(tile.X, tile.Y))
				return tile;
			rejected.Add(tile);
		}
		// Scoria, like Brimstone Crag ore, is buried in a known biome the bot may not have "seen" yet.
		// Scan the world for it directly (no 2-hour prospecting delay) with a wide radius, so a digger at
		// the sulphurous surface column locks onto ore hundreds of tiles below instead of wandering.
		if (Tiles.Ground is Landmark.BrimstoneCrag or Landmark.SulphurousSea)
		{
			var scanned = WorldScan.NearestBuriedTile(origin, sulphurGather ? SulphurSenseRadius : CragSenseRadius, Tiles.TileTypes, accept, unreachable, CragSenseStride);
			if (sulphurGather && System.Environment.GetEnvironmentVariable("AUTOTERRA_ABYSSDIAG") == "1" && (Main.GameUpdateCount + (uint)Bot.Id * 31) % 180 == 0)
				BotDiagnostics.Log(Bot, $"ABYSSDIAG find feet={origin} cluster={CalamityBiomes.ScoriaOreCluster()} scanned={(scanned.HasValue ? scanned.Value.ToString() : "null")} unreach={unreachable.Count}");
			return scanned;
		}
		if (!SensesBuriedOre)
			return null;
		return Tiles.TileTypes.Contains(TileID.Hive)
			? WorldScan.NearestBuriedTile(origin, HiveSenseRadius, Tiles.TileTypes, accept, unreachable, HiveSenseStride)
			: WorldScan.NearestBuriedTile(origin, BuriedSenseRadius, Tiles.TileTypes, accept, unreachable);
	}

	const int BuriedSenseAfterTicks = 2 * 60 * 60;
	const int BuriedSenseRadius = 50;
	const int CragSenseRadius = 160;
	const int SulphurSenseRadius = 520;
	const int CragSenseStride = 2;
	const int HiveSenseRadius = 200;
	const int HiveSenseStride = 4;

	readonly Dictionary<int, uint> prospectingSince = new();

	bool SensesBuriedOre => !Tiles.IsTree && !Tiles.OnSurface && prospectingSince.TryGetValue(step.ItemType, out uint since) && Main.GameUpdateCount - since > BuriedSenseAfterTicks;

	void Prospect()
	{
		if (prospectTarget is not Vector2 destination || Bot.Motor.HasArrived)
		{
			destination = ChooseProspectTarget();
			prospectTarget = destination;
			Bot.Motor.Stop();
		}
		var knowledge = BotWorldSystem.KnowledgeOf(Bot.Faction);
		bool inside = Tiles.Cavern ? InsideCavern(knowledge, Bot.CenterTile) : Tiles.Ground is Landmark home && Grounds.IsInside(knowledge, home, Bot.CenterTile);
		bool farGround = Tiles.Ground is Landmark && (!inside || Vector2.Distance(Bot.Center, destination) > FarProspectPixels);
		bool moving = InAbyssReach() ? SwimTo(destination, 32f)
			: SeaApproach() is Vector2 entry ? TravelOrTunnel(entry, 32f)
			: DeepOre() || Tiles.Ground is Landmark.Underworld or Landmark.BrimstoneCrag || farGround ? TravelOrTunnel(destination, 32f) : MoveToward(destination);
		if (moving)
			return;
		prospectDirection = -prospectDirection;
		prospectTarget = null;
		Bot.Motor.Stop();
	}

	bool MoveToward(Vector2 destination)
	{
		Bot.Motor.MoveTo(destination, 32f);
		return !Bot.Motor.IsStuck;
	}

	const int AbyssDiveReach = 260;

	// The dive is anchored on the actual Scoria ore column, not the surface-biome heuristic: the ore
	// lies deep at that X, so a digger over it must swim/sink straight down.
	int AbyssColumn()
	{
		var ore = CalamityBiomes.ScoriaOreCluster();
		return ore != Microsoft.Xna.Framework.Point.Zero ? ore.X : CalamityBiomes.SulphurousSeaColumn();
	}

	// Scoria and other sulphurous ore sit in the deep-water Abyss; the pathfinder finds no
	// walkable route down through open water, so once a digger has reached the ore column we
	// dive it straight toward the target (swimming/sinking, digging seafloor) instead of tunnelling.
	// Gate on the full-depth ore cluster, NOT CalamityBiomes.SulphurousPresent: that only scans near
	// the surface and never sees the deep Scoria, so it reports "absent" and would veto every dive.
	bool InAbyssReach() => Tiles.Ground == Landmark.SulphurousSea
		&& AbyssColumn() is int col && col != 0
		&& Math.Abs(Bot.CenterTile.X - col) <= AbyssDiveReach;

	// When a Scoria digger is still far from the ore column, the deep Abyss target is not pathable, so
	// the bot gives up and prospects on dry land. Send it to the reachable water surface above the ore
	// first; once it is in Abyss reach, InAbyssReach takes over and it dives down to the ore.
	Vector2? SeaApproach()
	{
		if (Tiles.Ground != Landmark.SulphurousSea || Tiles.OnSurface)
			return null;
		int col = AbyssColumn();
		if (col == 0 || Math.Abs(Bot.CenterTile.X - col) <= AbyssDiveReach)
			return null;
		return new Vector2(col * 16f + 8f, (TileQuery.SurfaceY(col) + 1) * 16f);
	}

	bool SwimTo(Vector2 destination, float radius)
	{
		Bot.Motor.DiveTo(destination, radius);
		if (Avatar.wet)
			Bot.Watchdog.RecordProgress();
		return !Bot.Motor.IsStuck || Avatar.wet;
	}

	const int DeepOreMarginTiles = 20;
	const int KnownCavernReach = 5000;

	bool InsideCavern(Factions.FactionKnowledge knowledge, Point tile) =>
		Tiles.Ground is Landmark ground && knowledge.SpanOf(ground) is var (minX, maxX) && tile.X >= minX && tile.X <= maxX && tile.Y > Main.rockLayer;

	static Vector2? CavernSpot(Factions.FactionKnowledge knowledge, Landmark ground, Point from)
	{
		if (ground == Landmark.Jungle && knowledge.SpanOf(ground) is var (minX, maxX) && ScoutTask.CavernJungleSpot(knowledge, from, minX, maxX, ScoutTask.JungleSpotMode.Farthest) is Point cavern)
			return cavern.ToWorldCoordinates(8f, 0f);
		return Grounds.PickUndergroundSpot(knowledge, ground);
	}

	static readonly HashSet<int> DeepOres = new()
	{
		TileID.Cobalt, TileID.Palladium, TileID.Mythril, TileID.Orichalcum, TileID.Adamantite, TileID.Titanium
	};

	bool DeepOre() => Tiles.Cavern || Tiles.TileTypes.Overlaps(DeepOres);

	Vector2 ChooseProspectTarget()
	{
		var here = Bot.CenterTile;
		var knowledge = BotWorldSystem.KnowledgeOf(Bot.Faction);
		if (Tiles.Cavern && knowledge.NearestKnown(here, Tiles.TileTypes, unreachable, KnownCavernReach) is Point remembered && !InsideCavern(knowledge, here))
			return remembered.ToWorldCoordinates();
		if (Tiles.Cavern && Tiles.Ground is Landmark cavernGround && !InsideCavern(knowledge, here) && CavernSpot(knowledge, cavernGround, here) is Vector2 deep)
			return deep;
		// Scoria ore hugs the deep sulphurous sea column (far from where the surface-biome classification
		// is densest, which PickSpot would pick). Aim diggers at the SURFACE of that column -- reachable
		// over the west road, so TravelOrTunnel does not noRoute on a deep underwater target -- and let
		// FindTarget's wide world-scan reach the ore below them once they arrive.
		if (!Tiles.Cavern && Tiles.Ground == Landmark.SulphurousSea && CalamityBiomes.ScoriaOreCluster() is Point ore && ore != Point.Zero)
			return new Vector2(ore.X * 16f + 8f, (TileQuery.SurfaceY(ore.X) - 2) * 16f);
		if (!Tiles.Cavern && Tiles.Ground is Landmark ground && !Grounds.IsInside(knowledge, ground, here) && Grounds.PickSpot(knowledge, ground, here) is Vector2 spot)
			return spot;
		if (Tiles.Ground == Landmark.BrimstoneCrag)
		{
			if (knowledge.NearestKnown(here, Tiles.TileTypes, unreachable, int.MaxValue) is Point knownOre)
				return knownOre.ToWorldCoordinates();
			int cragY = Math.Min(Main.UnderworldLayer + Grounds.CragDepth, Main.maxTilesY - 8);
			if (knowledge.SpanOf(Landmark.BrimstoneCrag) is var (cragMin, cragMax))
			{
				if (here.X < cragMin)
					prospectDirection = 1;
				else if (here.X > cragMax)
					prospectDirection = -1;
				else if (here.X + prospectDirection * ProspectDepthTiles < cragMin || here.X + prospectDirection * ProspectDepthTiles > cragMax)
					prospectDirection = -prospectDirection;
				return new Vector2(Utils.Clamp(here.X + prospectDirection * ProspectDepthTiles, cragMin, cragMax) * 16f, cragY * 16f);
			}
			int cragNext = here.X + prospectDirection * ProspectDepthTiles;
			if (cragNext < 50 || cragNext > Main.maxTilesX - 50)
				prospectDirection = -prospectDirection;
			return new Vector2(Utils.Clamp(here.X + prospectDirection * ProspectDepthTiles, 50, Main.maxTilesX - 50) * 16f, cragY * 16f);
		}
		if (Tiles.Ground == Landmark.Underworld)
		{
			int next = here.X + prospectDirection * ProspectDepthTiles;
			if (next < 50 || next > Main.maxTilesX - 50)
				prospectDirection = -prospectDirection;
			return new Vector2(Utils.Clamp(here.X + prospectDirection * ProspectDepthTiles, 50, Main.maxTilesX - 50) * 16f, here.Y * 16f);
		}
		if (Tiles.IsTree || Tiles.OnSurface)
		{
			int x = Utils.Clamp(here.X + prospectDirection * TreeProspectTiles, 50, Main.maxTilesX - 50);
			if (Tiles.Ground is Landmark home && knowledge.SpanOf(home) is var (minX, maxX) && (x < minX || x > maxX))
			{
				prospectDirection = -prospectDirection;
				x = Utils.Clamp(here.X + prospectDirection * TreeProspectTiles, minX, maxX);
			}
			return new Vector2(x * 16f, TileQuery.SurfaceY(x) * 16f - 24f);
		}
		if (DeepOre() && here.Y < Main.rockLayer + DeepOreMarginTiles)
		{
			int x = Utils.Clamp(here.X + prospectDirection * ProspectStepTiles, 50, Main.maxTilesX - 50);
			return new Vector2(x * 16f, (float)(Main.rockLayer + DeepOreMarginTiles * 2) * 16f);
		}
		if (!DeepOre() && !Tiles.TileTypes.Contains(TileID.Hellstone))
			return SidewaysProspect(here);
		if (CaveFinder.NearestUnvisitedCave(here, visitedCaves) is Point cave && (!DeepOre() || cave.Y > Main.rockLayer))
		{
			visitedCaves.Add(CaveFinder.RegionOf(cave));
			return cave.ToWorldCoordinates();
		}
		bool deepEnough = here.Y > Main.UnderworldLayer - 60;
		int targetX = Utils.Clamp(here.X + prospectDirection * ProspectStepTiles, 50, Main.maxTilesX - 50);
		int targetY = deepEnough ? here.Y : here.Y + ProspectDepthTiles;
		return new Vector2(targetX * 16f, targetY * 16f);
	}

	const int SidewaysStepTiles = 40;
	const float LavaFreeShare = 0.35f;

	static int LavaFreeDepth => (int)(Main.rockLayer + (Main.UnderworldLayer - Main.rockLayer) * LavaFreeShare);

	Vector2 SidewaysProspect(Point here)
	{
		int deepest = LavaFreeDepth;
		int edge = here.X + prospectDirection * SidewaysStepTiles;
		if (edge < 50 || edge > Main.maxTilesX - 50)
			prospectDirection = -prospectDirection;
		if (here.Y <= deepest && CaveFinder.NearestUnvisitedCave(here, visitedCaves, prospectDirection, deepest) is Point cave)
		{
			visitedCaves.Add(CaveFinder.RegionOf(cave));
			return cave.ToWorldCoordinates();
		}
		int x = Utils.Clamp(here.X + prospectDirection * SidewaysStepTiles, 50, Main.maxTilesX - 50);
		int shallowest = (int)Main.worldSurface + ProspectDepthTiles / 2;
		int y = here.Y < shallowest ? here.Y + ProspectDepthTiles : Math.Min(here.Y, deepest);
		return new Vector2(x * 16f, y * 16f);
	}
}

public sealed class PickupTask : BotTask
{
	const float SearchRadius = 16f * 20f;
	const int ForgetUnreachableTicks = 600;

	readonly HashSet<int> unreachable = new();
	int itemIndex = -1;
	uint unreachableClearedAt;

	public PickupTask(Bot bot) : base(bot) { }

	public override string NameKey => "Pickup";

	public override float Evaluate()
	{
		if (Main.GameUpdateCount - unreachableClearedAt > ForgetUnreachableTicks)
		{
			unreachable.Clear();
			unreachableClearedAt = Main.GameUpdateCount;
		}
		itemIndex = NearestWantedItem();
		if (itemIndex < 0)
			return 0f;
		var item = Main.item[itemIndex];
		Detail = item.Name;
		if (item.type == ItemID.FallenStar)
			return FallenStarPriority;
		if (ItemID.Sets.IsAPickup[item.type])
			return RestorePickupPriority;
		if (Bosses.BossCredit.LootPointNear(item.Center) is Vector2 loot && Vector2.Distance(item.Center, loot) < BossLootRadius)
			return BossLootPriority;
		if ((item.timeSinceItemSpawned < FreshDropTicks || IsMinedTreasure(item) || ResourceSources.IsWood(item.type)) && Vector2.Distance(item.Center, Bot.Center) < FreshDropRadius)
			return FreshDropPriority;
		bool planned = Bot.Brain.Plan is GatherStep gather && gather.ItemType == item.type;
		return planned ? 60f : 40f;
	}

	const float FreshDropRadius = 16f * 8f;
	const float RestorePickupPriority = 97f;
	const float LootTripRadius = 16f * 250f;
	const float FarPickupPixels = 16f * 30f;
	const float FallenStarPriority = 84f;
	const float BossLootRadius = 16f * 50f;
	const float BossLootPriority = 90f;
	const float FreshDropPriority = 86f;
	const int FreshDropTicks = 600;

	static readonly HashSet<int> Gems = new() { ItemID.Amethyst, ItemID.Topaz, ItemID.Sapphire, ItemID.Emerald, ItemID.Ruby, ItemID.Diamond, ItemID.Amber };

	static bool IsMinedTreasure(Item item) =>
		Gems.Contains(item.type) || item.createTile >= 0 && TileID.Sets.Ore[item.createTile];

	int NearestWantedItem()
	{
		int fallenStar = NearestVisibleFallenStar();
		if (fallenStar >= 0)
			return fallenStar;
		int restore = NearestNeededPickup();
		if (restore >= 0)
			return restore;
		int nearest = -1;
		var loot = Bosses.BossCredit.LootPointNear(Bot.Center);
		bool lootTrip = loot is Vector2 trip && Vector2.Distance(trip, Bot.Center) < LootTripRadius;
		float nearestDistance = lootTrip ? float.MaxValue : SearchRadius;
		for (int i = 0; i < Main.maxItems; i++)
		{
			var item = Main.item[i];
			if (!item.active)
				continue;
			float distance = Vector2.Distance(item.Center, Bot.Center);
			if (lootTrip && distance >= SearchRadius && Vector2.Distance(item.Center, loot.Value) >= BossLootRadius)
				continue;
			if (distance >= nearestDistance || unreachable.Contains(i) || ItemReservations.IsReservedForOther(i, Bot) || Junk.IsAbandoned(i) || InLava(item) || Junk.IsUnwanted(Bot, item))
				continue;
			if (!Inventory.HasRoomFor(Avatar, item) && !Bot.Brain.PlannedItemTypes.Contains(item.type))
				continue;
			nearest = i;
			nearestDistance = distance;
		}
		if (nearest >= 0 && !Inventory.HasRoomFor(Avatar, Main.item[nearest]) && !Junk.MakeRoomFor(Bot, Main.item[nearest]))
			return -1;
		return nearest;
	}

	const float PickupHealthFraction = 0.7f;
	const float PickupManaFraction = 0.5f;
	const float RestoreRadius = 16f * 15f;

	int NearestNeededPickup()
	{
		bool hurt = Avatar.statLife < Avatar.statLifeMax2 * PickupHealthFraction;
		bool drained = Avatar.statMana < Avatar.statManaMax2 * PickupManaFraction;
		if (!hurt && !drained)
			return -1;
		int nearest = -1;
		float nearestDistance = RestoreRadius;
		for (int i = 0; i < Main.maxItems; i++)
		{
			var item = Main.item[i];
			if (!item.active || !ItemID.Sets.IsAPickup[item.type] || unreachable.Contains(i) || InLava(item))
				continue;
			bool heals = item.type is ItemID.Heart or ItemID.CandyApple or ItemID.CandyCane;
			bool restoresMana = item.type is ItemID.Star or ItemID.SoulCake or ItemID.SugarPlum;
			if (!(heals && hurt || restoresMana && drained))
				continue;
			float distance = Vector2.Distance(item.Center, Bot.Center);
			if (distance < nearestDistance)
			{
				nearest = i;
				nearestDistance = distance;
			}
		}
		return nearest;
	}

	static bool InLava(Item item)
	{
		var tile = item.Center.ToTileCoordinates();
		return item.lavaWet || TileQuery.TouchesLava(tile.X, tile.Y) || TileQuery.TouchesLava(tile.X, tile.Y + 1);
	}

	int NearestVisibleFallenStar()
	{
		var origin = Bot.CenterTile;
		int nearest = -1;
		long nearestDistance = long.MaxValue;
		for (int i = 0; i < Main.maxItems; i++)
		{
			var item = Main.item[i];
			if (!item.active || item.type != ItemID.FallenStar || unreachable.Contains(i) || !Inventory.HasRoomFor(Avatar, item))
				continue;
			var tile = item.Center.ToTileCoordinates();
			if (Math.Abs(tile.X - origin.X) > WorldScan.ViewHalfWidth || Math.Abs(tile.Y - origin.Y) > WorldScan.ViewHalfHeight)
				continue;
			long distance = WorldScan.DistanceSq(origin, tile);
			if (distance < nearestDistance)
			{
				nearest = i;
				nearestDistance = distance;
			}
		}
		return nearest;
	}

	public override void Tick()
	{
		if (itemIndex < 0 || !Main.item[itemIndex].active)
		{
			IsFinished = true;
			return;
		}
		var item = Main.item[itemIndex];
		Vector2? ground = ItemID.Sets.ItemNoGravity[item.type] ? GroundBelow(item.Center) : null;
		var spot = ground ?? item.Center;
		if (Vector2.Distance(spot, Bot.Center) > FarPickupPixels)
		{
			Bot.Motor.ClimbingStraightUp = false;
			if (!TravelOrTunnel(spot, 8f))
			{
				unreachable.Add(itemIndex);
				IsFinished = true;
			}
			return;
		}
		if (ground != null && Math.Abs(spot.X - Bot.Center.X) < RiseAlignPixels && item.Center.Y < Bot.Center.Y - RiseMinPixels && RiseUp(item))
			return;
		Bot.Motor.ClimbingStraightUp = false;
		if (HopsUnder(item) && ++hopTicks <= HopGiveUpTicks)
		{
			Bot.Watchdog.RecordProgress();
			Bot.Motor.MoveTo(new Vector2(item.Center.X, Bot.Center.Y), 4f);
			if (Bot.Npc.velocity.Y == 0f)
				Bot.Motor.RequestJump();
			return;
		}
		Bot.Motor.MoveTo(spot, 8f);
		if (Bot.Motor.HasArrived)
			arrivedTicks++;
		else
			arrivedTicks = 0;
		if (!Bot.Motor.IsStuck && arrivedTicks < ArrivedGraceTicks)
			return;
		unreachable.Add(itemIndex);
		IsFinished = true;
	}

	const float HopReachPixels = 16f * 3f;
	const int HopGiveUpTicks = 180;
	int hopTicks;

	bool HopsUnder(Item item)
	{
		var body = Bot.Npc;
		float rise = body.position.Y - (item.position.Y + item.height);
		if (rise < 0f || rise > HopReachPixels || Math.Abs(item.Center.X - body.Center.X) > 16f * 2f)
			return false;
		int x = (int)(item.Center.X / 16f);
		for (int y = (int)(item.Center.Y / 16f) + 1; y <= (int)(body.position.Y / 16f); y++)
		{
			if (TileQuery.IsSolid(x, y) && !TileQuery.IsPlatform(x, y))
				return false;
		}
		return true;
	}

	const float RiseAlignPixels = 16f * 3f;
	const float RiseMinPixels = 16f * 2f;
	const int RiseGiveUpTicks = 600;
	int risingTicks;

	bool RiseUp(Item item)
	{
		if (++risingTicks > RiseGiveUpTicks)
			return false;
		Bot.Watchdog.RecordProgress();
		if (Bot.Motor.CanFly)
		{
			Bot.Motor.ClimbingStraightUp = false;
			Bot.Motor.MoveTo(item.Center, 8f);
			Bot.Motor.AirStrike(item.Center);
			return true;
		}
		if (!Bot.Hands.HasBridgeMaterial)
			return false;
		Bot.Motor.ClimbingStraightUp = true;
		return true;
	}

	public override void Stop()
	{
		Bot.Motor.ClimbingStraightUp = false;
		base.Stop();
	}

	const int ArrivedGraceTicks = 60;
	const int FloatGroundSearch = 40;

	static Vector2? GroundBelow(Vector2 spot)
	{
		var tile = spot.ToTileCoordinates();
		for (int y = tile.Y; y <= tile.Y + FloatGroundSearch; y++)
		{
			if (TileQuery.CanStandOn(tile.X, y + 1) && !TileQuery.IsSolid(tile.X, y))
				return new Vector2(tile.X * 16f + 8f, y * 16f);
		}
		return null;
	}
	int arrivedTicks;

	public override void Start()
	{
		base.Start();
		arrivedTicks = 0;
		risingTicks = 0;
		hopTicks = 0;
	}
}
