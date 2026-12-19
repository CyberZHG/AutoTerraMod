using System.Collections.Generic;
using Terraria;
using Terraria.ID;

namespace AutoTerraMod.Common.World;

public enum Landmark
{
	Dungeon,
	Corruption,
	Crimson,
	Jungle,
	Snow,
	Underworld,
	Hallow,
	Ocean,
	Temple,
	Desert,
	SulphurousSea,
	BrimstoneCrag,
	AstralInfection,
	DraedonLab
}

public static class CalamityBiomes
{
	const string CalamityMod = "CalamityMod";

	public static readonly Dictionary<int, Landmark> TileLandmarks = new();
	public static readonly Dictionary<int, Landmark> ItemGrounds = new();
	public static readonly Dictionary<int, Landmark?> ChestItems = new();

	static bool astralTilesSeen;
	static uint astralScanTick;

	public static bool AstralActive
	{
		get
		{
			if (!NPC.downedMechBossAny)
				return false;
			if (astralTilesSeen)
				return true;
			if (astralScanTick != 0 && Main.GameUpdateCount - astralScanTick < 1800)
				return false;
			astralScanTick = Main.GameUpdateCount == 0 ? 1 : Main.GameUpdateCount;
			astralTilesSeen = AstralTilesExist();
			return astralTilesSeen;
		}
	}

	static bool AstralTilesExist()
	{
		for (int x = 10; x < Main.maxTilesX - 10; x += 4)
			for (int y = 10; y < Main.maxTilesY - 10; y += 4)
			{
				var tile = Main.tile[x, y];
				if (tile.HasTile && TileLandmarks.TryGetValue(tile.TileType, out var land) && land == Landmark.AstralInfection)
					return true;
			}
		return false;
	}

	public static void Reset()
	{
		TileLandmarks.Clear();
		ItemGrounds.Clear();
		ChestItems.Clear();
		astralTilesSeen = false;
		astralScanTick = 0;
	}

	public static void Resolve()
	{
		Reset();
		var wanted = new (string item, Landmark land)[]
		{
			("SulphurousSand", Landmark.SulphurousSea),
			("StormlionMandible", Landmark.Desert),
			("BlightedGel", Landmarks.WorldEvil),
			("EssenceofHavoc", Landmark.Underworld),
			("InfernalSuevite", Landmark.BrimstoneCrag),
			("CryonicOre", Landmark.Snow),
			("PerennialOre", Landmark.Hallow),
			("StarblightSoot", Landmark.AstralInfection),
			("TitanHeart", Landmark.AstralInfection)
		};
		foreach (var (name, land) in wanted)
		{
			int item = FindModItem(name);
			if (item < 0)
				continue;
			ItemGrounds[item] = land;
			int tile = ContentSamples.ItemsByType[item].createTile;
			if (tile >= 0)
				TileLandmarks[tile] = land;
		}
		foreach (var tileName in new[] { "BrimstoneSlag", "InfernalSuevite" })
		{
			int tile = FindModTile(tileName);
			if (tile >= 0)
				TileLandmarks[tile] = Landmark.BrimstoneCrag;
		}
		foreach (var modTile in Terraria.ModLoader.ModContent.GetContent<Terraria.ModLoader.ModTile>())
		{
			if (modTile.Mod.Name != CalamityMod)
				continue;
			if (modTile.Name.StartsWith("Astral") && Main.tileSolid[modTile.Type] && !Main.tileFrameImportant[modTile.Type])
				TileLandmarks[modTile.Type] = Landmark.AstralInfection;
			else if (modTile.Name.StartsWith("Laboratory"))
				TileLandmarks[modTile.Type] = Landmark.DraedonLab;
		}
		foreach (var name in new[] { "ChargingStationItem", "PowerCellFactoryItem", "MysteriousCircuitry", "DubiousPlating" })
		{
			int item = FindModItem(name);
			if (item >= 0)
				ChestItems[item] = null;
		}
		foreach (var (name, ground) in new (string, Landmark)[]
		{
			("EncryptedSchematicJungle", Landmark.Jungle), ("EncryptedSchematicHell", Landmark.Underworld),
			("EncryptedSchematicIce", Landmark.Snow), ("EncryptedSchematicSunkenSea", Landmark.SulphurousSea),
			("EncryptedSchematicPlanetoid", Landmark.DraedonLab)
		})
		{
			int item = FindModItem(name);
			if (item >= 0)
				ChestItems[item] = ground;
		}
		ChestItems[ItemID.LihzahrdPowerCell] = Landmark.Temple;
	}

	static int FindModTile(string internalName) =>
		Terraria.ModLoader.ModContent.TryFind<Terraria.ModLoader.ModTile>(CalamityMod, internalName, out var modTile) ? modTile.Type : -1;

	public static bool NearSea(int x) => x < Main.maxTilesX / 5 || x > Main.maxTilesX - Main.maxTilesX / 5;

	static int FindModItem(string internalName)
	{
		foreach (var (type, sample) in ContentSamples.ItemsByType)
			if (type >= ItemID.Count && sample.ModItem is { } mod && mod.Mod.Name == CalamityMod && mod.Name == internalName)
				return type;
		return -1;
	}
}

public static class Landmarks
{
	public static Landmark? Classify(int x, int y, int tileType)
	{
		if (CalamityBiomes.TileLandmarks.TryGetValue(tileType, out var calamity))
			return calamity switch
			{
				Landmark.SulphurousSea => CalamityBiomes.NearSea(x) ? calamity : null,
				Landmark.BrimstoneCrag => y >= Main.UnderworldLayer ? calamity : null,
				_ => calamity
			};
		if (y >= Main.UnderworldLayer)
			return Landmark.Underworld;
		if (Main.tileDungeon[tileType])
			return Landmark.Dungeon;
		if (WorldGen.oceanDepths(x, y) && tileType is TileID.Sand or TileID.ShellPile)
			return Landmark.Ocean;
		return tileType switch
		{
			TileID.LihzahrdBrick => Landmark.Temple,
			TileID.HallowedGrass or TileID.Pearlstone or TileID.Pearlsand => Landmark.Hallow,
			TileID.Ebonstone or TileID.CorruptGrass => Landmark.Corruption,
			TileID.Crimstone or TileID.CrimsonGrass => Landmark.Crimson,
			TileID.JungleGrass or TileID.Hive => Landmark.Jungle,
			TileID.SnowBlock or TileID.IceBlock => Landmark.Snow,
			TileID.Sandstone or TileID.HardenedSand => Landmark.Desert,
			_ => null
		};
	}

	public static bool? DrunkCrimson;

	public static bool EvilIsCrimson => Main.drunkWorld ? DrunkCrimson ??= WorldGen.crimson : WorldGen.crimson;

	public static Landmark WorldEvil => EvilIsCrimson ? Landmark.Crimson : Landmark.Corruption;
}
