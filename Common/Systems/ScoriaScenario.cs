using System.Linq;
using AutoTerraMod.Common.Bots;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace AutoTerraMod.Common.Systems;

public sealed class ScoriaScenario : ModSystem
{
	const int ReportIntervalTicks = 1800;
	const string CalamityMod = "CalamityMod";

	static bool Active => HeadlessTestMode.Scenario == "scoria";

	static bool Force => System.Environment.GetEnvironmentVariable("AUTOTERRA_SCORIA_FORCE") == "1";

	static int scoriaTile = -1;
	static int scoriaItem = -1;
	static int pheromonesItem = -1;
	static int crateItem = -1;

	static int ModTile(string name) => ModContent.TryFind<ModTile>(CalamityMod, name, out var tile) ? tile.Type : -1;

	static int ModItem(string name) => ModContent.TryFind<ModItem>(CalamityMod, name, out var item) ? item.Type : -1;

	static void Log(string message) => ModContent.GetInstance<AutoTerraMod>().Logger.Info(message);

	public static void Prepare()
	{
		if (!Active)
			return;
		if (!Bosses.ModBosses.CalamityLoaded)
		{
			Log("scoria scenario skipped: Calamity not loaded");
			return;
		}

		scoriaTile = ModTile("ScoriaOre");
		scoriaItem = ModItem("ScoriaOre");
		pheromonesItem = ModItem("ExoticPheromones");
		crateItem = ModItem("SulphurousCrate");

		NPC.downedGolemBoss = true;
		Main.hardMode = true;

		Point? scoria = FindScoriaCluster();
		Point? surface = scoria is Point c ? SurfaceStandAbove(c.X) : null;
		Log($"scoria scenario: scoriaTile={scoriaTile} cluster={scoria} surfaceAbove={surface} scoriaItem={scoriaItem} pheromones={pheromonesItem} crate={crateItem} worldW={Main.maxTilesX}");

		foreach (var bot in BotWorldSystem.Bots)
		{
			bot.Personality.Aspiration = Aspiration.Angler;
			GiveEndgameKit(bot);
			if (surface is Point feet)
				bot.SavedFeetPosition = new Vector2(feet.X * 16f + 8f, (feet.Y + 1) * 16f);
		}

		foreach (var faction in BotWorldSystem.Factions)
		{
			if (scoria is Point ore)
				BotWorldSystem.KnowledgeOf(faction).RememberLandmark(World.Landmark.SulphurousSea, ore);
		}

		Log($"scoria gatherable check: For(scoria 7219)={Planning.ResourceSources.For(scoriaItem)?.GetType().Name ?? "null"} tilePresent={World.TilePresence.AnyExists(new[] { scoriaTile })} pheromonesSource={Planning.ResourceSources.For(pheromonesItem)?.GetType().Name ?? "null"}");
		foreach (var faction in BotWorldSystem.Factions)
		{
			var dragonfolly = Bosses.BossCredit.OpenChallengesFor(faction).FirstOrDefault(c => c.Name.Contains("Dragonfolly") || c.Name.Contains("痴愚"));
			if (dragonfolly != null)
			{
				Log($"scoria dragonfolly check [{faction.Name}]: gatherable={Bosses.BossRituals.SummonGatherable(dragonfolly)} gap={Bosses.BossRituals.GatherGap(dragonfolly)}");
				break;
			}
		}

		if (Force)
			ForceDragonfollyFocus();

		LogApproachProfile(scoria);

		Main.dayTime = true;
		Main.time = 0;
		Log("scoria scenario prepared: teams placed at the Sulphurous Sea with endgame + diving kit");
	}

	static void LogApproachProfile(Point? scoria)
	{
		if (scoria is not Point ore)
			return;
		int from = System.Math.Max(40, ore.X - 40);
		int to = System.Math.Min(Main.maxTilesX - 40, ore.X + 1500);
		var sb = new System.Text.StringBuilder($"scoria approach profile X{from}..{to} (surfaceY,drop-to-floor,liquid):");
		for (int x = from; x <= to; x += 30)
		{
			int sy = (int)Terraria.Utils.Clamp(World.TileQuery.SurfaceY(x), 10, Main.maxTilesY - 10);
			int floor = sy, liq = 0, lava = 0;
			for (int y = sy; y < System.Math.Min(sy + 200, Main.maxTilesY - 10); y++)
			{
				var t = Main.tile[x, y];
				if (t.LiquidAmount > 0) { liq++; if (t.LiquidType != Terraria.ID.LiquidID.Water) lava++; }
				if (World.TileQuery.IsSolid(x, y)) { floor = y; break; }
			}
			sb.Append($" {x}:s{sy}f{floor}{(liq > 0 ? $"L{liq}{(lava > 0 ? "!" : "")}" : "")}");
		}
		Log(sb.ToString());
	}

	static void ForceDragonfollyFocus()
	{
		var faction = BotWorldSystem.Factions.FirstOrDefault();
		if (faction == null)
			return;
		var open = Bosses.BossCredit.OpenChallengesFor(faction).ToList();
		var dragonfolly = open.FirstOrDefault(c => c.Name.Contains("Dragonfolly") || c.Name.Contains("痴愚"));
		if (dragonfolly == null)
		{
			Log($"scoria force: no open Dragonfolly for {faction.Name}; open=[{string.Join(", ", open.Select(c => c.Name))}]");
			return;
		}
		int credited = 0;
		foreach (var challenge in open)
		{
			if (challenge.BossType == dragonfolly.BossType)
				continue;
			faction.DefeatedBosses.Add(challenge.BossType);
			credited++;
		}
		var nowOpen = Bosses.BossCredit.OpenChallengesFor(faction).Take(3).Select(c => c.Name);
		Log($"scoria force: credited {credited} other open bosses for {faction.Name} (TRANSIENT, not saved); now open=[{string.Join(", ", nowOpen)}]");
	}

	static void GiveEndgameKit(Bot bot)
	{
		foreach (int type in new[]
		{
			ItemID.SDMG, ItemID.VortexHelmet, ItemID.VortexBreastplate, ItemID.VortexLeggings,
			ItemID.AnkhShield, ItemID.CharmofMyths, ItemID.WormScarf, ItemID.AngelWings,
			ItemID.DivingGear, ItemID.JellyfishNecklace, ItemID.ObsidianShield,
			ItemID.Picksaw
		})
			HeadlessTestMode.Give(bot, type, 1);
		HeadlessTestMode.Give(bot, ItemID.GoldenFishingRod, 1);
		HeadlessTestMode.Give(bot, ItemID.MasterBait, 50);
		HeadlessTestMode.Give(bot, ItemID.ChlorophyteBullet, 999);
		HeadlessTestMode.Give(bot, ItemID.SuperHealingPotion, 20);
		HeadlessTestMode.Give(bot, ItemID.GillsPotion, 20);
		if (bot.Avatar.statLifeMax < 500)
			HeadlessTestMode.Give(bot, ItemID.LifeCrystal, (500 - bot.Avatar.statLifeMax) / 20);
	}

	static Point? FindScoriaCluster()
	{
		if (scoriaTile < 0)
			return null;
		long westSumX = 0, westSumY = 0, eastSumX = 0, eastSumY = 0;
		int westCount = 0, eastCount = 0, westMinY = int.MaxValue, eastMinY = int.MaxValue;
		for (int x = 40; x < Main.maxTilesX - 40; x += 2)
		{
			bool west = x < Main.maxTilesX / 2;
			for (int y = (int)Main.worldSurface; y < Main.maxTilesY - 40; y += 2)
			{
				if (!Main.tile[x, y].HasTile || Main.tile[x, y].TileType != scoriaTile)
					continue;
				if (west) { westSumX += x; westSumY += y; westCount++; if (y < westMinY) westMinY = y; }
				else { eastSumX += x; eastSumY += y; eastCount++; if (y < eastMinY) eastMinY = y; }
			}
		}
		Log($"scoria geography: west count={westCount} minTopY={(westCount > 0 ? westMinY : -1)} centroidX={(westCount > 0 ? westSumX / westCount : -1)} | east count={eastCount} minTopY={(eastCount > 0 ? eastMinY : -1)} centroidX={(eastCount > 0 ? eastSumX / eastCount : -1)}");
		if (westCount == 0 && eastCount == 0)
			return null;
		bool pickWest = westCount >= eastCount;
		int count = pickWest ? westCount : eastCount;
		return new Point((int)((pickWest ? westSumX : eastSumX) / count), (int)((pickWest ? westSumY : eastSumY) / count));
	}

	static Point? SurfaceStandAbove(int centerX)
	{
		for (int radius = 0; radius < 400; radius++)
		{
			foreach (int x in new[] { centerX - radius, centerX + radius })
			{
				if (x < 40 || x >= Main.maxTilesX - 40)
					continue;
				if (DryFooting(x) is Point feet)
					return feet;
			}
		}
		return null;
	}

	static Point? DryFooting(int x)
	{
		for (int y = (int)Main.worldSurface - 60; y < Main.maxTilesY - 40; y++)
		{
			bool clearHead = !World.TileQuery.IsSolid(x, y - 1) && !World.TileQuery.IsSolid(x, y - 2) && Main.tile[x, y - 1].LiquidAmount == 0 && Main.tile[x, y - 2].LiquidAmount == 0;
			if (World.TileQuery.CanStandOn(x, y) && clearHead && Main.tile[x, y].LiquidAmount == 0)
				return new Point(x, y - 1);
		}
		return null;
	}

	public override void PostUpdateWorld()
	{
		if (!Active || Main.GameUpdateCount % ReportIntervalTicks != 0 || Main.GameUpdateCount < 60)
			return;
		foreach (var bot in BotWorldSystem.Bots)
		{
			int scoriaHeld = scoriaItem >= 0 ? Inventory.Count(bot.Avatar, scoriaItem) : 0;
			int pheromones = pheromonesItem >= 0 ? Inventory.Count(bot.Avatar, pheromonesItem) : 0;
			int crates = crateItem >= 0 ? Inventory.Count(bot.Avatar, crateItem) : 0;
			string where = bot.IsAlive ? bot.CenterTile.ToString() : "dead";
			Log($"scoria report: {bot.Name}/{bot.Faction.Name} at {where} goal={bot.Brain.GoalName} task={bot.Brain.Current?.NameKey} breath={bot.Avatar.breath}/{bot.Avatar.breathMax} scoria={scoriaHeld} pheromones={pheromones} crates={crates}");
		}
	}
}
