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

	static int sulphurSide;
	static bool sulphurSideScanned;

	public static bool SulphurousPresent
	{
		get
		{
			EnsureSulphurSide();
			return sulphurSide != 0;
		}
	}

	public static bool IsSulphurousSide(int x)
	{
		EnsureSulphurSide();
		if (sulphurSide == 0)
			return false;
		bool west = x < Main.maxTilesX / 2;
		return sulphurSide < 0 ? west : !west;
	}

	const int DeepWaterTiles = 14;
	static int vanillaOceanColumn;
	static int sulphurousSeaColumn;

	public static int SulphurousSeaColumn()
	{
		if (sulphurousSeaColumn != 0)
			return sulphurousSeaColumn;
		EnsureSulphurSide();
		if (sulphurSide == 0)
			return 0;
		bool west = sulphurSide < 0;
		int fifth = Main.maxTilesX / 5;
		int fallback = west ? 30 : Main.maxTilesX - 30;
		if (west)
		{
			for (int x = fifth; x >= 12; x--)
				if (WaterColumnDepth(x) >= DeepWaterTiles)
					return sulphurousSeaColumn = x;
		}
		else
		{
			for (int x = Main.maxTilesX - fifth; x < Main.maxTilesX - 12; x++)
				if (WaterColumnDepth(x) >= DeepWaterTiles)
					return sulphurousSeaColumn = x;
		}
		return sulphurousSeaColumn = fallback;
	}

	public static int SulphurousSeaSurfaceY()
	{
		int col = SulphurousSeaColumn();
		if (col == 0)
			return 0;
		WaterColumn(col, out int top, out _);
		return top;
	}

	static Microsoft.Xna.Framework.Point scoriaCluster = Microsoft.Xna.Framework.Point.Zero;
	static bool scoriaClusterScanned;

	// The sulphur-side heuristics above only sample near the surface, but Scoria ore sits deep in the
	// Abyss; sample the FULL column depth for the ore itself and return the denser side's centroid so
	// diggers aim at where the ore actually is, not where the surface biome is widest.
	public static Microsoft.Xna.Framework.Point ScoriaOreCluster()
	{
		if (scoriaClusterScanned)
			return scoriaCluster;
		scoriaClusterScanned = true;
		int tile = FindModTile("ScoriaOre");
		if (tile < 0)
			return scoriaCluster = Microsoft.Xna.Framework.Point.Zero;
		long westX = 0, westY = 0, eastX = 0, eastY = 0;
		int westCount = 0, eastCount = 0, half = Main.maxTilesX / 2;
		for (int x = 20; x < Main.maxTilesX - 20; x += 2)
			for (int y = (int)Main.worldSurface - 40; y < Main.maxTilesY - 20; y += 2)
			{
				if (!Main.tile[x, y].HasTile || Main.tile[x, y].TileType != tile)
					continue;
				if (x < half) { westX += x; westY += y; westCount++; }
				else { eastX += x; eastY += y; eastCount++; }
			}
		if (westCount == 0 && eastCount == 0)
			return scoriaCluster = Microsoft.Xna.Framework.Point.Zero;
		bool west = westCount >= eastCount;
		int count = west ? westCount : eastCount;
		return scoriaCluster = new Microsoft.Xna.Framework.Point((int)((west ? westX : eastX) / count), (int)((west ? westY : eastY) / count));
	}

	public static int VanillaOceanColumn()
	{
		if (vanillaOceanColumn != 0)
			return vanillaOceanColumn;
		EnsureSulphurSide();
		bool vanillaWest = sulphurSide > 0;
		int fifth = Main.maxTilesX / 5;
		int fallback = vanillaWest ? 30 : Main.maxTilesX - 30;
		if (vanillaWest)
		{
			for (int x = fifth; x >= 12; x--)
				if (WaterColumnDepth(x) >= DeepWaterTiles)
					return vanillaOceanColumn = x;
		}
		else
		{
			for (int x = Main.maxTilesX - fifth; x < Main.maxTilesX - 12; x++)
				if (WaterColumnDepth(x) >= DeepWaterTiles)
					return vanillaOceanColumn = x;
		}
		return vanillaOceanColumn = fallback;
	}

	public static int WaterColumnDepth(int x) => WaterColumn(x, out _, out _);

	public static int? DeepWaterMidpoint(int x, int minDepth)
	{
		if (WaterColumn(x, out int top, out int bottom) < minDepth)
			return null;
		return (top + bottom) / 2;
	}

	static int WaterColumn(int x, out int top, out int bottom)
	{
		top = bottom = 0;
		int maxY = Main.maxTilesY - 200;
		int y = (int)(Main.worldSurface * 0.35);
		while (y < maxY && Main.tile[x, y].LiquidAmount == 0)
		{
			if (WorldGen.SolidTile(x, y))
				return 0;
			y++;
		}
		if (y >= maxY)
			return 0;
		top = y;
		while (y < maxY && Main.tile[x, y].LiquidAmount > 0 && !WorldGen.SolidTile(x, y))
			y++;
		bottom = y;
		return y - top;
	}

	static void EnsureSulphurSide()
	{
		if (sulphurSideScanned)
			return;
		int sulphurTile = -1;
		foreach (var (tile, land) in TileLandmarks)
			if (land == Landmark.SulphurousSea)
			{
				sulphurTile = tile;
				break;
			}
		if (sulphurTile < 0)
			return;
		sulphurSideScanned = true;
		int west = 0, east = 0;
		int fifth = Main.maxTilesX / 5;
		int top = System.Math.Max(10, (int)Main.worldSurface - 80);
		int bottom = System.Math.Min(Main.maxTilesY - 10, (int)Main.worldSurface + 160);
		for (int y = top; y < bottom; y += 3)
		{
			for (int x = 10; x < fifth; x += 3)
				if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == sulphurTile)
					west++;
			for (int x = Main.maxTilesX - fifth; x < Main.maxTilesX - 10; x += 3)
				if (Main.tile[x, y].HasTile && Main.tile[x, y].TileType == sulphurTile)
					east++;
		}
		sulphurSide = west > east ? -1 : east > west ? 1 : 0;
	}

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

	public static bool AstralTilesExist()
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

	static Microsoft.Xna.Framework.Point? astralSite;
	static uint astralSiteTick;

	const int AstralCell = 40;

	public static Microsoft.Xna.Framework.Point? AstralSite()
	{
		if (astralSite.HasValue)
			return astralSite;
		if (astralSiteTick != 0 && Main.GameUpdateCount - astralSiteTick < 1800)
			return null;
		astralSiteTick = Main.GameUpdateCount == 0 ? 1 : Main.GameUpdateCount;
		var counts = new System.Collections.Generic.Dictionary<(int, int), int>();
		for (int x = 10; x < Main.maxTilesX - 10; x += 3)
			for (int y = 10; y < Main.maxTilesY - 10; y += 3)
			{
				var tile = Main.tile[x, y];
				if (tile.HasTile && TileLandmarks.TryGetValue(tile.TileType, out var land) && land == Landmark.AstralInfection)
				{
					var key = (x / AstralCell, y / AstralCell);
					counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
				}
			}
		if (counts.Count == 0)
			return null;
		var peak = (0, 0);
		int peakCount = -1;
		foreach (var entry in counts)
			if (entry.Value > peakCount)
			{
				peakCount = entry.Value;
				peak = entry.Key;
			}
		long sumX = 0, sumY = 0;
		int tiles = 0;
		int cx0 = (peak.Item1 - 1) * AstralCell, cx1 = (peak.Item1 + 2) * AstralCell;
		int cy0 = (peak.Item2 - 1) * AstralCell, cy1 = (peak.Item2 + 2) * AstralCell;
		for (int x = System.Math.Max(10, cx0); x < System.Math.Min(Main.maxTilesX - 10, cx1); x += 2)
			for (int y = System.Math.Max(10, cy0); y < System.Math.Min(Main.maxTilesY - 10, cy1); y += 2)
			{
				var tile = Main.tile[x, y];
				if (tile.HasTile && TileLandmarks.TryGetValue(tile.TileType, out var land) && land == Landmark.AstralInfection)
				{
					sumX += x;
					sumY += y;
					tiles++;
				}
			}
		if (tiles > 0)
			astralSite = new Microsoft.Xna.Framework.Point((int)(sumX / tiles), (int)(sumY / tiles));
		return astralSite;
	}

	public static bool AstralTilesNear(Microsoft.Xna.Framework.Point center, int radius = 70)
	{
		int count = 0;
		int x0 = System.Math.Max(5, center.X - radius), x1 = System.Math.Min(Main.maxTilesX - 5, center.X + radius);
		int y0 = System.Math.Max(5, center.Y - radius), y1 = System.Math.Min(Main.maxTilesY - 5, center.Y + radius);
		for (int x = x0; x <= x1; x += 2)
			for (int y = y0; y <= y1; y += 2)
			{
				var tile = Main.tile[x, y];
				if (tile.HasTile && TileLandmarks.TryGetValue(tile.TileType, out var land) && land == Landmark.AstralInfection && ++count >= 6)
					return true;
			}
		return false;
	}

	static System.Reflection.MethodInfo biomeLoaderUpdate;
	static object biomeLoaderInstance;
	static bool biomeLoaderResolved;

	static void ResolveBiomeLoader()
	{
		if (biomeLoaderResolved)
			return;
		biomeLoaderResolved = true;
		var asm = typeof(Terraria.ModLoader.ModBiome).Assembly;
		var t = asm.GetType("Terraria.ModLoader.BiomeLoader");
		if (t == null)
			return;
		biomeLoaderUpdate = t.GetMethod("UpdateBiomes", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new[] { typeof(Terraria.Player) }, null);
		var lm = asm.GetType("Terraria.ModLoader.LoaderManager");
		var get = lm?.GetMethod("Get", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
		if (get != null && get.IsGenericMethodDefinition)
		{
			try { biomeLoaderInstance = get.MakeGenericMethod(t).Invoke(null, null); }
			catch { biomeLoaderInstance = null; }
		}
	}

	public static bool ZoneAstralResolved
	{
		get { ResolveBiomeLoader(); return biomeLoaderUpdate != null && biomeLoaderInstance != null; }
	}

	public static string ZoneAstralDiag()
	{
		ResolveBiomeLoader();
		return $"method={(biomeLoaderUpdate != null)} instance={(biomeLoaderInstance != null)}";
	}

	public static bool UpdateModBiomes(Terraria.Player avatar)
	{
		ResolveBiomeLoader();
		if (biomeLoaderUpdate == null || biomeLoaderInstance == null)
			return false;
		try
		{
			biomeLoaderUpdate.Invoke(biomeLoaderInstance, new object[] { avatar });
			return true;
		}
		catch
		{
			return false;
		}
	}

	static System.Reflection.MethodInfo zoneAstralGetter;
	static System.Reflection.MethodInfo getCalamityPlayer;
	static bool zoneAstralGetterResolved;

	public static bool? GetZoneAstral(Terraria.Player avatar)
	{
		if (!zoneAstralGetterResolved)
		{
			zoneAstralGetterResolved = true;
			if (Terraria.ModLoader.ModLoader.TryGetMod(CalamityMod, out var mod)
				&& mod.GetType().Assembly.GetType("CalamityMod.CalPlayer.CalamityPlayer") is System.Type cp)
			{
				zoneAstralGetter = cp.GetProperty("ZoneAstral")?.GetGetMethod();
				foreach (var m in typeof(Terraria.Player).GetMethods())
					if (m.Name == "GetModPlayer" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
					{
						getCalamityPlayer = m.MakeGenericMethod(cp);
						break;
					}
			}
		}
		if (zoneAstralGetter == null || getCalamityPlayer == null)
			return null;
		try
		{
			var cp = getCalamityPlayer.Invoke(avatar, null);
			return cp == null ? null : (bool?)zoneAstralGetter.Invoke(cp, null);
		}
		catch
		{
			return null;
		}
	}

	public static void Reset()
	{
		TileLandmarks.Clear();
		ItemGrounds.Clear();
		ChestItems.Clear();
		astralTilesSeen = false;
		astralScanTick = 0;
		astralSite = null;
		astralSiteTick = 0;
		sulphurSide = 0;
		sulphurSideScanned = false;
		vanillaOceanColumn = 0;
		sulphurousSeaColumn = 0;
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
			("TitanHeart", Landmark.AstralInfection),
			("ScoriaOre", Landmark.SulphurousSea)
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
			return CalamityBiomes.IsSulphurousSide(x) ? null : Landmark.Ocean;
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
