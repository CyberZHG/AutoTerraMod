using System;
using System.Linq;
using AutoTerraMod.Common.Bosses;
using AutoTerraMod.Common.Planning;
using Microsoft.Xna.Framework;
using Terraria;

namespace AutoTerraMod.Common.Bots.Tasks;

public sealed class DraedonLabTask : BotTask
{
	const float ReachPixels = 16f * 4f;
	const int BaseRadiusTiles = 220;

	DraedonStep step;

	public DraedonLabTask(Bot bot) : base(bot) { }

	public override string NameKey => "DraedonLab";

	public override float Evaluate()
	{
		if (Bot.Brain.Plan is not DraedonStep draedon)
			return 0f;
		step = draedon;
		Detail = Lang.GetItemNameValue(step.Schematic);
		return 57f;
	}

	public override void Tick()
	{
		if (!DraedonMachines.Available || DraedonMachines.CodebreakerNear(Bot.Faction.BaseTile, BaseRadiusTiles) is not { } cb)
		{
			IsFinished = true;
			return;
		}
		int schematicID = DraedonMachines.SchematicID(step.Schematic);
		int computer = DraedonArsenal.FindItemPublic("DecryptionComputer");
		int cell = DraedonArsenal.FindItemPublic("DraedonPowerCell");
		int cost = cb.DecryptionCellCost > 0 ? cb.DecryptionCellCost : DraedonArsenal.CellCost(step.Schematic);

		if (!cb.ContainsDecryptionComputer)
		{
			if (Inventory.Count(Avatar, computer) <= 0)
			{
				IsFinished = true;
				return;
			}
			if (!WalkTo(cb.Center))
				return;
			Inventory.Consume(Avatar, new[] { computer }, 1);
			cb.SetDecryptionComputer(true);
			Done("installed Decryption Computer");
			return;
		}

		if (!cb.ContainsSensorArray)
		{
			int sensor = DraedonArsenal.FindItemPublic("LongRangedSensorArray");
			if (Inventory.Count(Avatar, sensor) <= 0)
			{
				IsFinished = true;
				return;
			}
			if (!WalkTo(cb.Center))
				return;
			Inventory.Consume(Avatar, new[] { sensor }, 1);
			cb.SetSensorArray(true);
			Done("installed Sensor Array");
			return;
		}

		if (cb.HeldSchematicID != schematicID)
		{
			if (Inventory.Count(Avatar, step.Schematic) <= 0)
			{
				IsFinished = true;
				return;
			}
			if (!WalkTo(cb.Center))
				return;
			Inventory.Consume(Avatar, new[] { step.Schematic }, 1);
			cb.SetSchematic(schematicID);
			Done($"inserted {Lang.GetItemNameValue(step.Schematic)}");
			return;
		}

		if (cb.InputtedCellCount < cost)
		{
			int carried = Inventory.Count(Avatar, cell);
			if (carried > 0)
			{
				if (!WalkTo(cb.Center))
					return;
				int insert = Math.Min(carried, cost - cb.InputtedCellCount);
				Inventory.Consume(Avatar, new[] { cell }, insert);
				cb.SetCells(cb.InputtedCellCount + insert);
				Done($"loaded power cells ({cb.InputtedCellCount}/{cost})");
				return;
			}
			if (!Inventory.HasRoomForType(Avatar, cell))
			{
				var filler = new Item();
				filler.SetDefaults(cell);
				if (!Junk.MakeRoomFor(Bot, filler))
				{
					IsFinished = true;
					return;
				}
			}
			var chest = Building.BaseStorage.ChestWith(Bot.Faction, cell, Bot.Center);
			if (chest != null)
			{
				if (!WalkTo(new Vector2(chest.x * 16f + 8f, chest.y * 16f)))
					return;
				Building.BaseStorage.Withdraw(Avatar, chest, cell, cost - cb.InputtedCellCount);
				Bot.Watchdog.RecordProgress();
				return;
			}
			var factory = DraedonMachines.FactoriesNear(Bot.Faction.BaseTile, BaseRadiusTiles)
				.Where(f => f.CellStack > 0)
				.OrderByDescending(f => f.CellStack)
				.Select(f => (DraedonMachines.Factory?)f)
				.FirstOrDefault();
			if (factory is { } fac)
			{
				if (!WalkTo(fac.Center))
					return;
				Collect(fac, cell);
				return;
			}
			IsFinished = true;
			return;
		}

		if (cb.DecryptionCountdown <= 0 && cb.CanDecrypt())
		{
			if (!WalkTo(cb.Center))
				return;
			cb.StartDecryption();
			Done($"started decrypting {Lang.GetItemNameValue(step.Schematic)}");
			return;
		}
		IsFinished = true;
	}

	void Collect(DraedonMachines.Factory fac, int cell)
	{
		int available = fac.CellStack;
		if (available <= 0)
		{
			IsFinished = true;
			return;
		}
		var item = new Item();
		item.SetDefaults(cell);
		item.stack = available;
		var leftover = Inventory.Add(Avatar, item);
		int remaining = leftover == null || leftover.IsAir ? 0 : leftover.stack;
		fac.CellStack = remaining;
		if (available - remaining <= 0)
		{
			IsFinished = true;
			return;
		}
		BotDiagnostics.Log(Bot, $"DRAEDON collected {available - remaining} power cells");
		Bot.Watchdog.RecordProgress();
	}

	bool WalkTo(Vector2 target)
	{
		if (Vector2.Distance(Bot.Center, target) <= ReachPixels)
		{
			Bot.Motor.Stop();
			return true;
		}
		if (!TravelOrTunnel(target, ReachPixels))
			IsFinished = true;
		return false;
	}

	void Done(string message)
	{
		BotDiagnostics.Log(Bot, "DRAEDON " + message);
		Bot.Watchdog.RecordProgress();
		Accomplished = true;
		IsFinished = true;
	}
}
