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
		DraedonArsenal.Reset();
		DraedonMachines.Reset();
		audited = false;
		astralRepairDone = false;
	}

	static bool audited;

	public override void PostUpdateWorld()
	{
		RepairAstralMeteorIfMissing();
		if (audited || !CalamityLoaded || !BotDiagnostics.Enabled || Main.GameUpdateCount < 600)
			return;
		audited = true;
		BotDiagnostics.LogWorld($"WORLDEVIL drunk={Main.drunkWorld} WorldGen.crimson={Terraria.WorldGen.crimson} evilIsCrimson={World.Landmarks.EvilIsCrimson} corruptBiome={World.TilePresence.AnyExists(new[] { (int)TileID.Ebonstone, (int)TileID.CorruptGrass })} crimsonBiome={World.TilePresence.AnyExists(new[] { (int)TileID.Crimstone, (int)TileID.CrimsonGrass })}");
		AuditSummonMaterials();
		DiagnoseDraedonLab();
		DiagnoseAstralLocation();
	}

	static void DiagnoseAstralLocation()
	{
		int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue, count = 0;
		long sumX = 0, sumY = 0;
		for (int x = 10; x < Main.maxTilesX - 10; x += 2)
			for (int y = 10; y < Main.maxTilesY - 10; y += 2)
			{
				var tile = Main.tile[x, y];
				if (!tile.HasTile || !World.CalamityBiomes.TileLandmarks.TryGetValue(tile.TileType, out var land) || land != World.Landmark.AstralInfection)
					continue;
				count++;
				sumX += x;
				sumY += y;
				if (x < minX) minX = x;
				if (x > maxX) maxX = x;
				if (y < minY) minY = y;
				if (y > maxY) maxY = y;
			}
		if (count == 0)
		{
			BotDiagnostics.LogWorld("ASTRALLOC: no astral tiles found");
			return;
		}
		BotDiagnostics.LogWorld($"ASTRALLOC count={count} xRange={minX}..{maxX} yRange={minY}..{maxY} centroid=({sumX / count},{sumY / count}) worldW={Main.maxTilesX} surf={(int)Main.worldSurface} dungeonX={Main.dungeonX}");
		BotDiagnostics.LogWorld($"ZONEASTRAL resolved={World.CalamityBiomes.ZoneAstralResolved} {World.CalamityBiomes.ZoneAstralDiag()}");
		TestZoneAstralAt((int)(sumX / count), (int)(sumY / count));
		var profile = new System.Text.StringBuilder("ASTRALPATH surfaceY/liquid X" + maxX + "..1500:");
		for (int x = maxX; x <= Math.Min(maxX + 520, Main.maxTilesX - 10); x += 20)
		{
			int sy = (int)Terraria.Utils.Clamp(World.TileQuery.SurfaceY(x), 10, Main.maxTilesY - 10);
			int liq = 0, lavaOrAcid = 0;
			for (int y = sy; y < Math.Min(sy + 160, Main.maxTilesY - 10); y++)
			{
				var t = Main.tile[x, y];
				if (t.LiquidAmount > 0) { liq++; if (t.LiquidType != Terraria.ID.LiquidID.Water) lavaOrAcid++; }
			}
			profile.Append($" {x}:y{sy}{(liq > 0 ? $"L{liq}{(lavaOrAcid > 0 ? "!" : "")}" : "")}");
		}
		BotDiagnostics.LogWorld(profile.ToString());
	}

	static bool astralRepairDone;
	static bool astralResolved;
	static System.Reflection.MethodInfo placeAstralMeteor;

	static void RepairAstralMeteorIfMissing()
	{
		if (astralRepairDone || !CalamityLoaded || !Main.hardMode || Main.netMode == 1 || Main.GameUpdateCount < 600)
			return;
		if (!astralResolved)
		{
			astralResolved = true;
			if (ModLoader.TryGetMod("CalamityMod", out var mod))
				placeAstralMeteor = mod.GetType().Assembly.GetType("CalamityMod.World.AstralBiome")
					?.GetMethod("PlaceAstralMeteor", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
		}
		astralRepairDone = true;
		if (placeAstralMeteor == null)
		{
			BotDiagnostics.LogWorld("ASTRALREPAIR: could not resolve CalamityMod.World.AstralBiome.PlaceAstralMeteor");
			return;
		}
		if (World.CalamityBiomes.AstralTilesExist())
			return;
		var avatar = Main.player[Systems.BotWorldSystem.FirstAvatarSlot];
		bool wasActive = avatar.active;
		avatar.active = true;
		try
		{
			placeAstralMeteor.Invoke(null, null);
			BotDiagnostics.LogWorld($"ASTRALREPAIR invoked PlaceAstralMeteor (bot avatars are active=false, so Calamity skipped it at WoF); astralTilesNow={World.CalamityBiomes.AstralTilesExist()}");
		}
		catch (Exception e)
		{
			BotDiagnostics.LogWorld($"ASTRALREPAIR failed: {e.InnerException?.Message ?? e.Message}");
		}
		finally
		{
			avatar.active = wasActive;
		}
	}

	static bool zoneAstralTested;
	static void TestZoneAstralAt(int tileX, int tileY)
	{
		if (zoneAstralTested || !World.CalamityBiomes.ZoneAstralResolved)
			return;
		zoneAstralTested = true;
		var avatar = Main.player[Systems.BotWorldSystem.FirstAvatarSlot];
		var savedPos = avatar.position;
		bool savedActive = avatar.active;
		var sharedScene = Main.SceneMetrics;
		var testScene = new Terraria.SceneMetrics();
		try
		{
			avatar.position = new Microsoft.Xna.Framework.Vector2(tileX * 16f, tileY * 16f);
			avatar.active = true;
			Main.SceneMetrics = testScene;
			testScene.ScanAndExportToMain(new Terraria.SceneMetricsScanSettings { BiomeScanCenterPositionInWorld = avatar.Center, ScanOreFinderData = false });
			World.CalamityBiomes.UpdateModBiomes(avatar);
			BotDiagnostics.LogWorld($"ZONEASTRAL test at ({tileX},{tileY}): ZoneAstral={World.CalamityBiomes.GetZoneAstral(avatar)}");
		}
		catch (Exception e)
		{
			BotDiagnostics.LogWorld($"ZONEASTRAL test failed: {e.InnerException?.Message ?? e.Message}");
		}
		finally
		{
			Main.SceneMetrics = sharedScene;
			avatar.position = savedPos;
			avatar.active = savedActive;
		}
	}

	static void DiagnoseDraedonLab()
	{
		try
		{
			BotDiagnostics.LogWorld("=== DRAEDON LAB DIAGNOSTIC ===");
			System.Reflection.Assembly calamity = null;
			var keywords = new[] { "Schematic", "PowerCell", "Codebreaker", "Decryption", "Charging", "Voltage", "Draedon", "Contact", "Mirror", "Planetoid" };
			foreach (var (type, sample) in ContentSamples.ItemsByType)
			{
				if (type < ItemID.Count || sample.ModItem is not { } mod || mod.Mod.Name != "CalamityMod")
					continue;
				calamity ??= mod.GetType().Assembly;
				if (keywords.Any(k => mod.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
					BotDiagnostics.LogWorld($"ITEM {mod.Name}#{type} \"{Lang.GetItemNameValue(type)}\" createTile={sample.createTile} value={sample.value}");
			}
			foreach (var modTile in ModContent.GetContent<ModTile>())
				if (modTile.Mod.Name == "CalamityMod" && keywords.Any(k => modTile.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
					BotDiagnostics.LogWorld($"TILE {modTile.Name}#{modTile.Type}");
			if (calamity == null)
				return;
			var world = calamity.GetType("CalamityMod.CalamityWorld") ?? calamity.GetType("CalamityMod.World.CalamityWorld");
			if (world != null)
				foreach (var field in world.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
					if (keywords.Any(k => field.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
						BotDiagnostics.LogWorld($"FLAG CalamityWorld.{field.Name} = {field.GetValue(null)}");
			foreach (var te in ModContent.GetContent<ModTileEntity>())
			{
				if (te.Mod.Name != "CalamityMod" || !keywords.Any(k => te.GetType().Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
					continue;
				var methods = te.GetType().GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
					.Select(m => m.Name).Where(n => !n.StartsWith("get_") && !n.StartsWith("set_"));
				BotDiagnostics.LogWorld($"TILEENTITY {te.GetType().Name} methods=[{string.Join(",", methods)}]");
			}
			int chunk = FindCalamityItem("AstralChunk");
			foreach (var recipe in RecipeIndex.For(chunk))
				foreach (var c in recipe.Conditions)
				{
					var pred = (Delegate)(typeof(Condition).GetField("Predicate")?.GetValue(c) ?? typeof(Condition).GetProperty("Predicate")?.GetValue(c));
					if (pred != null)
						BotDiagnostics.LogWorld($"COND \"{c.Description?.Value}\" -> {pred.Method.DeclaringType?.FullName}.{pred.Method.Name}");
				}
			int powerCellsInChests = 0;
			int planetoid = FindCalamityItem("EncryptedSchematicPlanetoid");
			int jungle = FindCalamityItem("EncryptedSchematicJungle");
			int cell = FindCalamityItem("DraedonPowerCell");
			string jungleAt = "none", planetoidAt = "none";
			foreach (var chest in Main.chest)
				if (chest != null)
					foreach (var item in chest.item)
						if (item != null && item.stack > 0)
						{
							if (item.type == jungle)
								jungleAt = $"{chest.x},{chest.y}";
							if (item.type == planetoid)
								planetoidAt = $"{chest.x},{chest.y}";
							if (item.type == cell)
								powerCellsInChests += item.stack;
						}
			BotDiagnostics.LogWorld($"WORLD schematics jungle#{jungle}@[{jungleAt}] planetoid#{planetoid}@[{planetoidAt}]; powercells#{cell} in chests={powerCellsInChests}");
			if (world != null)
				foreach (var field in world.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
					if (field.FieldType == typeof(bool) || field.FieldType == typeof(int))
						BotDiagnostics.LogWorld($"ALLFLAG CalamityWorld.{field.Name}({field.FieldType.Name}) = {field.GetValue(null)}");
			foreach (var calType in calamity.GetTypes())
				foreach (var field in calType.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
				{
					if (field.FieldType != typeof(bool) && field.FieldType != typeof(int))
						continue;
					bool downed = calType.Name.Contains("Downed", StringComparison.OrdinalIgnoreCase);
					bool astral = field.Name.Contains("stral", StringComparison.OrdinalIgnoreCase) || field.Name.Contains("eteor", StringComparison.OrdinalIgnoreCase);
					if (downed || astral)
						BotDiagnostics.LogWorld($"CALFLAG {calType.Name}.{field.Name}({field.FieldType.Name}) = {field.GetValue(null)}");
				}
			int ashes = FindCalamityItem("AshesofCalamity");
			if (ashes > 0)
			{
				var droppers = new List<string>();
				var dr = new List<Terraria.GameContent.ItemDropRules.DropRateInfo>();
				for (int n = 1; n < NPCLoader.NPCCount; n++)
				{
					dr.Clear();
					foreach (var rule in Main.ItemDropsDB.GetRulesForNPCID(n, false))
						rule.ReportDroprates(dr, new Terraria.GameContent.ItemDropRules.DropRateInfoChainFeed(1f));
					if (dr.Any(d => d.itemId == ashes))
						droppers.Add($"{InternalName(n) ?? n.ToString()}#{n}(boss={ContentSamples.NpcsByNetId[n].boss},chall={BossCatalog.ChallengeOf(n) != null})");
				}
				BotDiagnostics.LogWorld($"ASHESDIAG item#{ashes} droppers=[{string.Join(",", droppers)}] bossDrops=[{string.Join(",", ResourceSources.BossDropsOf(ashes))}] shimmer=[{string.Join(",", ResourceSources.ShimmerSourcesOf(ashes))}]");
			}
			var teType = ModContent.GetContent<ModTileEntity>().FirstOrDefault(t => t.GetType().Name == "TECodebreaker")?.GetType();
			if (teType != null)
				foreach (var field in teType.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
					BotDiagnostics.LogWorld($"TEFIELD TECodebreaker.{field.Name} : {field.FieldType.Name}");
			var draedon = new[] { planetoid, jungle, cell, FindCalamityItem("CodebreakerBase"), FindCalamityItem("DecryptionComputer"), FindCalamityItem("VoltageRegulationSystem"), FindCalamityItem("EncryptedSchematicHell"), FindCalamityItem("EncryptedSchematicIce"), FindCalamityItem("EncryptedSchematicSunkenSea") };
			for (int i = 0; i < Main.chest.Length; i++)
			{
				var chest = Main.chest[i];
				if (chest == null)
					continue;
				var hits = chest.item.Where(it => it != null && it.stack > 0 && draedon.Contains(it.type))
					.Select(it => $"{(ContentSamples.ItemsByType.TryGetValue(it.type, out var s) ? s.ModItem?.Name : it.type.ToString())}x{it.stack}").ToList();
				if (hits.Count > 0)
					BotDiagnostics.LogWorld($"LABCHEST tile({chest.x},{chest.y}) [{string.Join(",", hits)}]");
			}
			foreach (var (nm, it) in new[] { ("CodebreakerBase", FindCalamityItem("CodebreakerBase")), ("DecryptionComputer", FindCalamityItem("DecryptionComputer")), ("DraedonPowerCell", cell), ("EncryptedSchematicPlanetoid", planetoid), ("EncryptedSchematicJungle", jungle), ("VoltageRegulationSystem", FindCalamityItem("VoltageRegulationSystem")), ("ChargingStationItem", FindCalamityItem("ChargingStationItem")), ("PowerCellFactoryItem", FindCalamityItem("PowerCellFactoryItem")) })
			{
				var recs = RecipeIndex.For(it);
				string how = recs.Count == 0 ? "NO RECIPE" : string.Join(" | ", recs.Select(r => $"@tile[{string.Join(",", r.requiredTile.Where(t => t >= 0).Select(TileName))}]: " + string.Join("+", r.requiredItem.Select(ri => $"{(ContentSamples.ItemsByType.TryGetValue(ri.type, out var s) ? s.ModItem?.Name ?? Lang.GetItemNameValue(ri.type) : ri.type.ToString())}x{ri.stack}"))));
				BotDiagnostics.LogWorld($"ACQUIRE {nm}#{it}: source={DescribeSource(it)} drop={ResourceSources.HasDropSource(it)} recipes={recs.Count} [{how}]");
			}
			var parts = new[] { ("ChargingStationItem", FindCalamityItem("ChargingStationItem")), ("PowerCellFactoryItem", FindCalamityItem("PowerCellFactoryItem")), ("DraedonPowerCell", cell), ("MysteriousCircuitry", FindCalamityItem("MysteriousCircuitry")), ("DubiousPlating", FindCalamityItem("DubiousPlating")) };
			foreach (var (nm, it) in parts)
			{
				int inChests = Main.chest.Where(c => c != null).SelectMany(c => c.item).Where(i => i != null && i.type == it).Sum(i => i.stack);
				BotDiagnostics.LogWorld($"STOCK {nm}#{it}: inChests={inChests}");
			}
			foreach (var (nm, it) in new[] { ("Station", FindCalamityItem("ChargingStationItem")), ("Factory", FindCalamityItem("PowerCellFactoryItem")), ("Circuitry", FindCalamityItem("MysteriousCircuitry")), ("Plating", FindCalamityItem("DubiousPlating")) })
			{
				var cs = Main.chest.Where(c => c != null && c.item.Any(i => i != null && i.type == it && i.stack > 0)).ToList();
				if (cs.Count == 0)
				{
					BotDiagnostics.LogWorld($"PARTCHESTS {nm}#{it}: none");
					continue;
				}
				var ys = cs.Select(c => c.y).OrderBy(y => y).ToList();
				int surf = (int)Main.worldSurface, rock = (int)Main.rockLayer;
				int nSurf = cs.Count(c => c.y < surf), nCav = cs.Count(c => c.y >= rock), nLab = cs.Count(c => NearLabTile(c.x, c.y));
				BotDiagnostics.LogWorld($"PARTCHESTS {nm}#{it}: chests={cs.Count} Ymin={ys[0]} Ymed={ys[ys.Count / 2]} Ymax={ys[^1]} surface(<{surf})={nSurf} cavern(>={rock})={nCav} labAdjacent={nLab} shallow=[{string.Join(",", cs.OrderBy(c => c.y).Take(5).Select(c => $"({c.x},{c.y})"))}]");
			}
			foreach (var (label, nm) in new[] { ("CodebreakerBase", "CodebreakerBase"), ("DecryptionComputer", "DecryptionComputer"), ("SchematicPlanetoid", "EncryptedSchematicPlanetoid"), ("SchematicJungle", "EncryptedSchematicJungle") })
				DiagnoseIngredients(label, FindCalamityItem(nm));
			var townNpcs = Main.npc.Where(n => n != null && n.active && n.townNPC).Select(n => Lang.GetNPCNameValue(n.type)).Distinct();
			BotDiagnostics.LogWorld($"TOWNNPCS present=[{string.Join(",", townNpcs)}]");
			bool wireSeller = Main.npc.Any(n => n != null && n.active && n.townNPC && n.type == NPCID.Mechanic);
			BotDiagnostics.LogWorld($"WIRE sold={Planning.Shops.IsSold(ItemID.Wire)} mechanicPresent={wireSeller}");
			foreach (var (label, center) in new[] { ("Hell", new Microsoft.Xna.Framework.Point(3654, 1096)), ("Jungle", new Microsoft.Xna.Framework.Point(3203, 807)), ("Planetoid", PlanetoidCenter(world)) })
				LabSignature(label, center);
			ScanAstral();
			ScanFrontier();
			ScanLunar();
			BotDiagnostics.LogWorld("=== END DRAEDON LAB DIAGNOSTIC ===");
		}
		catch (Exception e)
		{
			BotDiagnostics.LogWorld($"DRAEDON LAB DIAGNOSTIC failed: {e}");
		}
	}

	static bool NearLabTile(int cx, int cy)
	{
		for (int x = cx - 6; x <= cx + 6; x++)
			for (int y = cy - 6; y <= cy + 6; y++)
				if (Main.tile[x, y].HasTile && World.CalamityBiomes.TileLandmarks.TryGetValue(Main.tile[x, y].TileType, out var land) && land == World.Landmark.DraedonLab)
					return true;
		return false;
	}

	static (int count, int minX, int maxX, int minY, int maxY) BiomeExtent(World.Landmark landmark)
	{
		int count = 0, minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
		for (int x = 10; x < Main.maxTilesX - 10; x += 4)
			for (int y = 10; y < Main.maxTilesY - 10; y += 4)
			{
				var tile = Main.tile[x, y];
				if (!tile.HasTile || !World.CalamityBiomes.TileLandmarks.TryGetValue(tile.TileType, out var land) || land != landmark)
					continue;
				count++;
				if (x < minX) minX = x;
				if (x > maxX) maxX = x;
				if (y < minY) minY = y;
				if (y > maxY) maxY = y;
			}
		return (count, minX, maxX, minY, maxY);
	}

	static void ScanAstral()
	{
		var (count, minX, maxX, minY, maxY) = BiomeExtent(World.Landmark.AstralInfection);
		BotDiagnostics.LogWorld(count == 0
			? $"ASTRAL biome ABSENT (no astral tiles; downedMechBossAny={NPC.downedMechBossAny} downedMech1/2/3={NPC.downedMechBoss1}/{NPC.downedMechBoss2}/{NPC.downedMechBoss3})"
			: $"ASTRAL biome present ~{count * 16} tiles X[{minX}..{maxX}] Y[{minY}..{maxY}] center~({(minX + maxX) / 2},{(minY + maxY) / 2}) downedMechAny={NPC.downedMechBossAny}");
	}

	static void ScanFrontier()
	{
		var (count, minX, maxX, minY, maxY) = BiomeExtent(World.Landmark.BrimstoneCrag);
		BotDiagnostics.LogWorld(count == 0
			? "CRAG biome ABSENT (no brimstone tiles)"
			: $"CRAG biome present ~{count * 16} tiles X[{minX}..{maxX}] Y[{minY}..{maxY}] center~({(minX + maxX) / 2},{(minY + maxY) / 2})");
		foreach (var faction in Systems.BotWorldSystem.Factions)
		{
			var know = Systems.BotWorldSystem.KnowledgeOf(faction);
			string Pos(World.Landmark l) => know.LandmarkOf(l)?.ToString() ?? "unknown";
			BotDiagnostics.LogWorld($"FRONTIER {faction.Name}: Crag={Pos(World.Landmark.BrimstoneCrag)} Temple={Pos(World.Landmark.Temple)} Ocean={Pos(World.Landmark.Ocean)} Jungle={Pos(World.Landmark.Jungle)}");
		}
	}

	static void ScanLunar()
	{
		int manip = ItemID.LunarCraftingStation;
		foreach (var faction in Systems.BotWorldSystem.Factions)
		{
			bool placed = Stations.BaseHas(faction, TileID.LunarCraftingStation);
			int stored = Building.BaseStorage.Count(faction, manip);
			int carried = Systems.BotWorldSystem.Bots.Where(b => b.FactionId == faction.Id).Sum(b => Inventory.Count(b.Avatar, manip));
			int Frag(int t) => Building.BaseStorage.Count(faction, t);
			BotDiagnostics.LogWorld($"LUNAR {faction.Name}: manipPlaced={placed} manipStored={stored} carried={carried} frags Solar={Frag(ItemID.FragmentSolar)} Vortex={Frag(ItemID.FragmentVortex)} Nebula={Frag(ItemID.FragmentNebula)} Stardust={Frag(ItemID.FragmentStardust)} sigilStored={Frag(ItemID.CelestialSigil)}");
		}
		foreach (var recipe in RecipeIndex.For(ItemID.CelestialSigil))
		{
			string ings = string.Join(", ", recipe.requiredItem.Where(i => i != null && !i.IsAir).Select(i => $"{i.Name}x{i.stack}"));
			string tiles = string.Join(", ", recipe.requiredTile.Where(t => t >= 0).Select(t => TileID.Search.TryGetName(t, out var n) ? n : $"#{t}"));
			BotDiagnostics.LogWorld($"SIGILRECIPE ings=[{ings}] tiles=[{tiles}]");
		}
		foreach (var faction in Systems.BotWorldSystem.Factions)
		{
			var cb = DraedonMachines.CodebreakerNear(faction.BaseTile, 220);
			int factories = DraedonMachines.FactoriesNear(faction.BaseTile, 220).Count();
			string cbState = cb is { } c ? $"computer={c.ContainsDecryptionComputer} held={c.HeldSchematicID} cells={c.InputtedCellCount}" : "NONE";
			var summoner = Systems.BotWorldSystem.Bots.Where(b => b.FactionId == faction.Id && b.IsAlive).MaxBy(b => b.Personality.Combat);
			long summonerCoins = summoner != null ? Terraria.Utils.CoinsCount(out _, summoner.Avatar.inventory) : -1;
			BotDiagnostics.LogWorld($"DRAEDONSTATE {faction.Name}: codebreaker=[{cbState}] factories={factories} summonerCoins={summonerCoins} charging={Building.BaseStorage.Count(faction, FindCalamityItem("ChargingStationItem"))} circuitry={Building.BaseStorage.Count(faction, FindCalamityItem("MysteriousCircuitry"))} plating={Building.BaseStorage.Count(faction, FindCalamityItem("DubiousPlating"))}");
		}
		foreach (var faction in Systems.BotWorldSystem.Factions)
		{
			var next = Bosses.BossCredit.NextChallengeFor(faction);
			bool wants = next?.BossType == NPCID.MoonLordCore || faction.WantsRefight(NPCID.MoonLordCore);
			var summoner = Systems.BotWorldSystem.Bots.FirstOrDefault(b => b.FactionId == faction.Id && b.IsAlive && BossGoal.IsSummoner(b));
			BotDiagnostics.LogWorld($"MLSTATE {faction.Name}: next={next?.Name ?? "none"} wantsMoonLord={wants} summoner={(summoner != null ? summoner.Id.ToString() : "NONE")}");
		}
	}

	static Microsoft.Xna.Framework.Point PlanetoidCenter(Type world)
	{
		var field = world?.GetField("PlanetoidLabCenter", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
		return field?.GetValue(null) is Microsoft.Xna.Framework.Vector2 v ? new Microsoft.Xna.Framework.Point((int)(v.X / 16f), (int)(v.Y / 16f)) : new Microsoft.Xna.Framework.Point(-1, -1);
	}

	static void LabSignature(string label, Microsoft.Xna.Framework.Point center)
	{
		if (center.X < 0)
			return;
		const int R = 22;
		var tiles = new Dictionary<int, int>();
		var walls = new Dictionary<int, int>();
		for (int x = Math.Max(1, center.X - R); x <= Math.Min(Main.maxTilesX - 2, center.X + R); x++)
			for (int y = Math.Max(1, center.Y - R); y <= Math.Min(Main.maxTilesY - 2, center.Y + R); y++)
			{
				var t = Main.tile[x, y];
				if (t.HasTile && t.TileType >= TileID.Count)
					tiles[t.TileType] = tiles.GetValueOrDefault(t.TileType) + 1;
				if (t.WallType >= WallID.Count)
					walls[t.WallType] = walls.GetValueOrDefault(t.WallType) + 1;
			}
		string Top(Dictionary<int, int> d, Func<int, string> name) =>
			string.Join(", ", d.OrderByDescending(e => e.Value).Take(6).Select(e => $"{name(e.Key)}#{e.Key}x{e.Value}"));
		BotDiagnostics.LogWorld($"LABSIG {label}({center.X},{center.Y}) tiles=[{Top(tiles, t => TileLoader.GetTile(t)?.Name ?? "?")}] walls=[{Top(walls, w => WallLoader.GetWall(w)?.Name ?? "?")}]");
	}

	static int FindCalamityItem(string internalName)
	{
		foreach (var (type, sample) in ContentSamples.ItemsByType)
			if (type >= ItemID.Count && sample.ModItem is { } mod && mod.Mod.Name == "CalamityMod" && mod.Name == internalName)
				return type;
		return -1;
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
		foreach (var boss in bosses)
			BotDiagnostics.LogWorld($"CALFALLBACK name={InternalName(boss.boss)} prog={boss.progression:0.####}"
				+ $" summon={(ContentSamples.ItemsByType.TryGetValue(boss.summon, out var summonSample) ? summonSample.ModItem?.Name : boss.summon.ToString())}"
				+ $" parts={string.Join(",", boss.parts.Select(InternalName))}");
		DumpModDownedState();
	}

	static void DumpModDownedState()
	{
		var modded = BossCatalog.Challenges.Where(challenge => challenge.BossType >= NPCID.Count).ToList();
		int done = modded.Count(challenge => challenge.IsDefeated());
		int unobtainable = modded.Count(challenge => !challenge.IsDefeated() && BossRituals.SummonUnobtainable(challenge));
		BotDiagnostics.LogWorld($"=== MODDED BOSS DOWNED STATE (snapshot): {done}/{modded.Count} defeated, {unobtainable} unobtainable, {modded.Count - done - unobtainable} remaining-obtainable ===");
		foreach (var challenge in modded)
			BotDiagnostics.LogWorld($"CALDOWNED [{challenge.Name}]={InternalName(challenge.BossType)} downed={challenge.IsDefeated()} unlocked={challenge.IsUnlocked} unobtainable={BossRituals.SummonUnobtainable(challenge)}");
		DumpDownedBossSystemFields();
	}

	static void DumpDownedBossSystemFields()
	{
		if (!ModLoader.TryGetMod("CalamityMod", out var calamity))
			return;
		var downedTypes = calamity.Code.GetTypes()
			.Where(type => type.Name.Contains("Downed", StringComparison.OrdinalIgnoreCase)
				|| type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
					.Any(field => field.FieldType == typeof(bool) && field.Name.StartsWith("downed", StringComparison.OrdinalIgnoreCase)))
			.ToList();
		BotDiagnostics.LogWorld($"CALDOWNEDTYPE candidates: {string.Join(", ", downedTypes.Select(type => type.FullName))}");
		foreach (var type in downedTypes)
			foreach (var field in type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
				.Where(field => field.FieldType == typeof(bool) && field.Name.StartsWith("downed", StringComparison.OrdinalIgnoreCase))
				.OrderBy(field => field.Name))
			{
				bool value = (bool)field.GetValue(null);
				if (value || type.Name.Contains("Downed", StringComparison.OrdinalIgnoreCase))
					BotDiagnostics.LogWorld($"CALDOWNEDFIELD {type.Name}.{field.Name} = {value}");
			}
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
				DiagnoseRecipes(challenge, trigger.Item, new HashSet<int>(), 0);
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

	static void DiagnoseRecipes(BossChallenge challenge, int item, HashSet<int> visited, int depth)
	{
		if (item <= 0 || depth > 8 || !visited.Add(item) || ResourceSources.For(item) != null)
			return;
		foreach (var recipe in RecipeIndex.For(item))
		{
			var conds = recipe.Conditions.Select(c => $"{c.Description?.Value ?? "?"}={SafeMet(c)}");
			var tiles = recipe.requiredTile.Where(t => t >= 0)
				.Select(t => $"{TileName(t)}#{t}(present={World.TilePresence.AnyExists(new[] { t })})");
			BotDiagnostics.LogWorld($"[{challenge.Name}] RECIPE {ItemName(item)} station=[{string.Join(",", tiles)}] conds=[{string.Join(",", conds)}]");
			foreach (var ingredient in recipe.requiredItem)
				DiagnoseRecipes(challenge, ingredient.type, visited, depth + 1);
		}
	}

	static string SafeMet(Condition c)
	{
		try { return c.IsMet().ToString(); }
		catch { return "err"; }
	}

	static string DescribeSource(int item) => ResourceSources.For(item) switch
	{
		TileSource t => $"Tile(ground={t.Ground})",
		NpcSource n => $"Npc(ground={n.Ground},rare={n.IsRare})",
		ChestSource c => $"Chest(ground={c.Ground})",
		_ => "none"
	};

	static string TileName(int tile) =>
		tile >= TileID.Count && TileLoader.GetTile(tile) is { } modTile ? $"{modTile.Mod.Name}:{modTile.Name}" : $"vanilla#{tile}";

	static void DiagnoseIngredients(string label, int item)
	{
		foreach (var recipe in RecipeIndex.For(item))
		{
			var tiles = recipe.requiredTile.Where(t => t >= 0).Select(t => $"{TileName(t)}present={World.TilePresence.AnyExists(new[] { t })}");
			var ings = recipe.requiredItem.Select(ri => $"{(ContentSamples.ItemsByType.TryGetValue(ri.type, out var s) ? s.ModItem?.Name ?? Lang.GetItemNameValue(ri.type) : ri.type.ToString())}x{ri.stack}[{DescribeSource(ri.type)} recipes={RecipeIndex.For(ri.type).Count} shop={Shops.IsSold(ri.type)}]");
			BotDiagnostics.LogWorld($"INGRED {label} station=[{string.Join(",", tiles)}] conds=[{string.Join(",", recipe.Conditions.Select(c => SafeMet(c)))}] items=[{string.Join(" ", ings)}]");
		}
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
