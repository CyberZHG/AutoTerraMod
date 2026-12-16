using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace AutoTerraMod.Common.Bosses;

public static class DraedonMachines
{
	const string CalamityMod = "CalamityMod";
	const BindingFlags Instance = BindingFlags.Public | BindingFlags.Instance;

	static Assembly calamity;
	static Type codebreakerType;
	static Type factoryType;
	static bool resolved;

	static readonly Dictionary<string, FieldInfo> fields = new();

	public static void Reset()
	{
		resolved = false;
		calamity = null;
		codebreakerType = null;
		factoryType = null;
		fields.Clear();
	}

	static void Resolve()
	{
		if (resolved)
			return;
		foreach (var te in ModContent.GetContent<ModTileEntity>())
		{
			if (te.Mod.Name != CalamityMod)
				continue;
			var type = te.GetType();
			if (type.Name == "TECodebreaker")
				codebreakerType = type;
			else if (type.Name == "TEPowerCellFactory")
				factoryType = type;
		}
		if (codebreakerType != null)
			calamity = codebreakerType.Assembly;
		if (codebreakerType != null && factoryType != null)
			resolved = true;
	}

	static FieldInfo Field(Type type, string name)
	{
		string key = type.Name + "." + name;
		if (!fields.TryGetValue(key, out var info))
			fields[key] = info = type.GetField(name, Instance);
		return info;
	}

	public static bool Available
	{
		get
		{
			Resolve();
			return codebreakerType != null && factoryType != null;
		}
	}

	public readonly struct Codebreaker
	{
		readonly TileEntity entity;
		internal Codebreaker(TileEntity entity) => this.entity = entity;

		public Point Origin => new(entity.Position.X, entity.Position.Y);
		public Vector2 Center => new(entity.Position.X * 16f + 40f, entity.Position.Y * 16f + 64f);
		int GetInt(string name) => (int)Field(codebreakerType, name).GetValue(entity);
		bool GetBool(string name) => (bool)Field(codebreakerType, name).GetValue(entity);
		void Set(string name, object value) => Field(codebreakerType, name).SetValue(entity, value);

		public int HeldSchematicID => GetInt(nameof(HeldSchematicID));
		public int InputtedCellCount => GetInt(nameof(InputtedCellCount));
		public int DecryptionCountdown => GetInt(nameof(DecryptionCountdown));
		public bool ContainsDecryptionComputer => GetBool(nameof(ContainsDecryptionComputer));
		public bool ContainsSensorArray => GetBool(nameof(ContainsSensorArray));

		public void SetDecryptionComputer(bool value) => Set("ContainsDecryptionComputer", value);
		public void SetSensorArray(bool value) => Set("ContainsSensorArray", value);
		public void SetSchematic(int schematicID) => Set("HeldSchematicID", schematicID);
		public void SetCells(int count) => Set("InputtedCellCount", count);

		public int DecryptionCellCost
		{
			get
			{
				var prop = codebreakerType.GetProperty("DecryptionCellCost", BindingFlags.Public | BindingFlags.Instance);
				return prop == null ? 0 : (int)prop.GetValue(entity);
			}
		}

		public bool CanDecrypt()
		{
			var prop = codebreakerType.GetProperty("CanDecryptHeldSchematic", BindingFlags.Public | BindingFlags.Instance);
			return prop != null && (bool)prop.GetValue(entity);
		}

		int TotalTime()
		{
			var prop = codebreakerType.GetProperty("DecryptionTotalTime", BindingFlags.Public | BindingFlags.Instance);
			return prop == null ? 7200 : (int)prop.GetValue(entity);
		}

		public void StartDecryption()
		{
			Set("InitialCellCountBeforeDecrypting", InputtedCellCount);
			Set("DecryptionCountdown", TotalTime());
		}
	}

	public readonly struct Factory
	{
		readonly TileEntity entity;
		internal Factory(TileEntity entity) => this.entity = entity;

		public Point Origin => new(entity.Position.X, entity.Position.Y);
		public Vector2 Center => new(entity.Position.X * 16f + 32f, entity.Position.Y * 16f + 32f);

		public int CellStack
		{
			get
			{
				var prop = factoryType.GetProperty("CellStack", BindingFlags.Public | BindingFlags.Instance);
				return prop == null ? 0 : (short)prop.GetValue(entity);
			}
			set
			{
				var prop = factoryType.GetProperty("CellStack", BindingFlags.Public | BindingFlags.Instance);
				prop?.SetValue(entity, (short)value);
			}
		}
	}

	public static IEnumerable<Codebreaker> Codebreakers()
	{
		if (!Available)
			yield break;
		foreach (var entity in TileEntity.ByID.Values)
			if (entity.GetType() == codebreakerType)
				yield return new Codebreaker(entity);
	}

	public static IEnumerable<Factory> Factories()
	{
		if (!Available)
			yield break;
		foreach (var entity in TileEntity.ByID.Values)
			if (entity.GetType() == factoryType)
				yield return new Factory(entity);
	}

	static int DistSq(Point a, Point b)
	{
		int dx = a.X - b.X, dy = a.Y - b.Y;
		return dx * dx + dy * dy;
	}

	public static Codebreaker? CodebreakerNear(Point baseTile, int maxTiles)
	{
		Codebreaker? best = null;
		int bestDist = maxTiles * maxTiles;
		foreach (var cb in Codebreakers())
		{
			int dist = DistSq(cb.Origin, baseTile);
			if (dist <= bestDist)
			{
				bestDist = dist;
				best = cb;
			}
		}
		return best;
	}

	public static IEnumerable<Factory> FactoriesNear(Point baseTile, int maxTiles)
	{
		int max = maxTiles * maxTiles;
		return Factories().Where(f => DistSq(f.Origin, baseTile) <= max);
	}

	public static bool TierUnlocked(int tier)
	{
		Resolve();
		var handler = calamity?.GetType("CalamityMod.CustomRecipes.RecipeUnlockHandler");
		var field = handler?.GetField($"HasUnlockedT{tier}ArsenalRecipes", BindingFlags.Public | BindingFlags.Static);
		return field != null && (bool)field.GetValue(null);
	}

	public static int SchematicID(int schematicItemType)
	{
		if (!Available)
			return 0;
		var dict = calamity.GetType("CalamityMod.Systems.Collections.EncryptedSchematicIDRelationshipDict");
		var tryGetKey = dict?.GetMethod("TryGetKey", BindingFlags.Public | BindingFlags.Static);
		if (tryGetKey == null)
			return 0;
		object[] args = { schematicItemType, 0 };
		return (bool)tryGetKey.Invoke(null, args) ? (int)args[1] : 0;
	}
}
