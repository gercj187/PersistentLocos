//FILE:		LocoLimit.cs

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using DV.ThingTypes;
using HarmonyLib;
using UnityEngine;

namespace PersistentLocos
{
	// =========================
	// LOK-LIMIT
	// =========================
	// Früher: Prefix auf CarSpawner.SpawnCar, der bei erreichtem Limit null zurückgab. Das übersprang die Prefixes
	// anderer Mods und CarSpawner.SpawnCars ist nicht auf null vorbereitet (NullReferenceException bei den Kupplungen,
	// Folgefehler in anderen Mods/Patches). Hinweis aus der Community, umgesetzt in 1.07.
	//
	// Jetzt: Es wird gar nicht erst gespawnt. Ein Bahnhof spawnt seine Loks nur beim Übergang
	// "Spieler außerhalb → innerhalb des Spawn-Radius" (StationLocoSpawner.playerEnteredLocoSpawnRange false → true).
	// Würde die nächste Lok-Gruppe eines Bahnhofs das Limit überschreiten, halten wir dieses Feld auf true –
	// der Bahnhof (Vanilla-Update bzw. die Spawn-Routine der Multiplayer-Mod beim Host) sieht dann keinen Übergang
	// und ruft den Spawner gar nicht auf. Kein Patch überspringt eine Methode, die Liste der Loktypen bleibt unverändert
	// (die Multiplayer-Mod greift per Index darauf zu und würde bei einer leeren Liste abstürzen).
	//
	// Zählung: echte Loks in der Welt (CarSpawner.AllCars, IsLoco) ohne Demonstratoren/Restaurations-Loks (uniqueCar)
	// und ohne selbst gespawnte Loks (playerSpawnedCar). Tender zählen nicht. Kein Zähler im Spielstand mehr –
	// die Zahl stimmt dadurch immer, egal wie eine Lok verschwindet.
	internal static class LocoLimit
	{
		private static readonly HashSet<StationLocoSpawner> spawners = new HashSet<StationLocoSpawner>();
		private static readonly HashSet<StationLocoSpawner> blocked = new HashSet<StationLocoSpawner>();
		private static readonly HashSet<StationLocoSpawner> forcedWhileLoading = new HashSet<StationLocoSpawner>();
		private static readonly List<StationLocoSpawner> dead = new List<StationLocoSpawner>();

		private static AccessTools.FieldRef<StationLocoSpawner, bool>? enteredRef;
		private static AccessTools.FieldRef<StationLocoSpawner, int>? nextIndexRef;
		private static FieldInfo? groupsField;
		private static readonly Dictionary<Type, FieldInfo?> liveriesFieldByType = new Dictionary<Type, FieldInfo?>();
		// Loks (ohne Tender) je Lok-Gruppe eines Bahnhofs – einmal pro Bahnhof per Reflection gelesen, danach nur noch Array-Zugriff
		private static readonly Dictionary<StationLocoSpawner, int[]> groupLocos = new Dictionary<StationLocoSpawner, int[]>();
		private static bool reflectionDone;

		private static Driver? driver;
		private static bool worldReady;
		private static float nextRecount;

		/// <summary>Loks in der Welt, die zum Limit zählen (letzte Zählung).</summary>
		public static int Count { get; private set; }

		public static int Limit => Main.Settings.LocoLimit;
		public static int SpawnerCount => spawners.Count;
		public static int BlockedCount => blocked.Count;

		/// <summary>Sperre funktioniert (Feld gefunden). Sonst gibt es kein Limit – wird einmal gewarnt.</summary>
		public static bool GateAvailable => enteredRef != null;

		public static bool WorldReady => worldReady;

		/// <summary>Bahnhof ist wegen des Limits gesperrt.</summary>
		public static bool IsBlocked(StationLocoSpawner s) => s != null && blocked.Contains(s);

		/// <summary>Spieler ist (laut Bahnhof) im Spawn-Radius – dann spawnt der Bahnhof nicht erneut.</summary>
		public static bool IsEntered(StationLocoSpawner s) => s != null && enteredRef != null && enteredRef(s);

		// =========================
		// REFLECTION (einmalig, ohne AccessTools-Log-Spam)
		// =========================
		private static void InitReflection()
		{
			if (reflectionDone)
				return;
			reflectionDone = true;

			const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
			var t = typeof(StationLocoSpawner);

			if (t.GetField("playerEnteredLocoSpawnRange", all)?.FieldType == typeof(bool))
				enteredRef = AccessTools.FieldRefAccess<StationLocoSpawner, bool>("playerEnteredLocoSpawnRange");
			else
				Main.Warn("StationLocoSpawner.playerEnteredLocoSpawnRange not found – the locomotive limit cannot block station spawns in this game version!");

			groupsField = t.GetField("locoTypeGroupsToSpawn", all);
			if (t.GetField("nextLocoGroupSpawnIndex", all)?.FieldType == typeof(int))
				nextIndexRef = AccessTools.FieldRefAccess<StationLocoSpawner, int>("nextLocoGroupSpawnIndex");
			if (groupsField == null || nextIndexRef == null)
				Main.Log("Loco group fields not found – every station spawn is counted as one locomotive.");
		}

		// =========================
		// ZÄHLEN
		// =========================
		/// <summary>Zählt die Loks, die zum Limit gehören.</summary>
		public static int CountWorldLocos()
		{
			var cs = CarSpawner.Instance;
			if (cs == null || cs.AllCars == null)
				return 0;

			int n = 0;
			foreach (TrainCar car in cs.AllCars)
			{
				if (car != null && car.IsLoco && !car.uniqueCar && !car.playerSpawnedCar)
					n++;
			}
			return n;
		}

		private static void Recount()
		{
			int before = Count;
			Count = CountWorldLocos();
			nextRecount = Time.unscaledTime + 0.25f;
			if (before != Count && Main.DebugOn)
				Main.Log($"Locomotives in the world: {Count} / {Limit}");
		}

		/// <summary>Loks (ohne Tender) in der Gruppe, die dieser Bahnhof als Nächstes spawnen würde (unbekannt → 1).</summary>
		private static int LocosInNextGroup(StationLocoSpawner s)
		{
			if (nextIndexRef == null)
				return 1;
			if (!groupLocos.TryGetValue(s, out var counts))
			{
				counts = ReadGroupLocos(s);
				groupLocos[s] = counts;
			}
			int index;
			try { index = nextIndexRef(s); }
			catch { return 1; }
			return index >= 0 && index < counts.Length ? counts[index] : 1;
		}

		// Einmal pro Bahnhof: Lok-Gruppen auslesen (die Liste ändert sich zur Laufzeit nicht)
		private static int[] ReadGroupLocos(StationLocoSpawner s)
		{
			try
			{
				if (groupsField == null || !(groupsField.GetValue(s) is IList groups) || groups.Count == 0)
					return Array.Empty<int>();

				var result = new int[groups.Count];
				for (int g = 0; g < groups.Count; g++)
				{
					result[g] = 1;
					object? group = groups[g];
					if (group == null)
						continue;

					var gt = group.GetType();
					if (!liveriesFieldByType.TryGetValue(gt, out var lf))
					{
						lf = gt.GetField("liveries", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
						liveriesFieldByType[gt] = lf;
					}
					if (lf == null || !(lf.GetValue(group) is IEnumerable liveries))
						continue;

					int n = 0;
					foreach (object o in liveries)
						if (o is TrainCarLivery l && !CarTypes.IsTender(l))
							n++;
					result[g] = Math.Max(1, n);
				}
				return result;
			}
			catch
			{
				return Array.Empty<int>();
			}
		}

		// =========================
		// SPERRE
		// =========================
		private static void Evaluate()
		{
			dead.Clear();
			foreach (var s in spawners)
			{
				if (s == null)
				{
					dead.Add(s!);
					continue;
				}

				bool isBlocked = Count + LocosInNextGroup(s) > Limit;
				bool was = blocked.Contains(s);
				if (isBlocked && !was)
				{
					blocked.Add(s);
					if (Main.DebugOn)
						Main.Log($"{s.name}: station spawn blocked ({Count} / {Limit} locomotives)");
				}
				else if (!isBlocked && was)
				{
					blocked.Remove(s);
					if (Main.DebugOn)
						Main.Log($"{s.name}: station spawn allowed again ({Count} / {Limit} locomotives)");
				}
			}

			foreach (var s in dead)
			{
				spawners.Remove(s);
				blocked.Remove(s);
				forcedWhileLoading.Remove(s);
				groupLocos.Remove(s);
			}
		}

		private static void HoldBlocked()
		{
			if (enteredRef == null)
				return;
			foreach (var s in blocked)
				if (s != null)
					enteredRef(s) = true;		// kein Übergang false → true → kein Spawn
		}

		/// <summary>Bahnhof angemeldet (Postfix StationLocoSpawner.Start).</summary>
		internal static void Register(StationLocoSpawner s)
		{
			if (s == null)
				return;
			InitReflection();
			EnsureDriver();
			spawners.Add(s);

			if (!Mp.CanModifyWorld)
				return;

			if (!worldReady)
			{
				// Bis die Wagen geladen und gezählt sind, nichts spawnen lassen (danach wieder freigeben)
				if (enteredRef != null && !enteredRef(s))
				{
					enteredRef(s) = true;
					forcedWhileLoading.Add(s);
				}
				return;
			}

			Evaluate();
			HoldBlocked();
		}

		/// <summary>Nach jedem Spawn (Postfix CarSpawner.SpawnCars): sofort neu zählen, damit kein zweiter Bahnhof im selben Frame überzieht.</summary>
		internal static void OnCarsSpawned(List<TrainCar>? cars)
		{
			if (cars == null || !worldReady || !Mp.CanModifyWorld)
				return;

			bool anyLoco = false;
			foreach (var c in cars)
				if (c != null && c.IsLoco) { anyLoco = true; break; }
			if (!anyLoco)
				return;

			Recount();
			Evaluate();
			HoldBlocked();
		}

		/// <summary>Limit/Einstellungen geändert (auch Host-Werte im MP).</summary>
		internal static void SettingsChanged()
		{
			if (!worldReady)
				return;
			if (!Mp.CanModifyWorld)
			{
				blocked.Clear();
				return;
			}
			Recount();
			Evaluate();
			HoldBlocked();
		}

		// =========================
		// TAKT (eigenes MonoBehaviour, läuft nach allen Update/Coroutinen eines Frames)
		// =========================
		private static void EnsureDriver()
		{
			if (driver != null)
				return;
			var go = new GameObject("PersistentLocos.LocoLimit");
			UnityEngine.Object.DontDestroyOnLoad(go);
			driver = go.AddComponent<Driver>();
		}

		/// <summary>Welt fertig geladen und alle Wagen da (wie CareerRework/PersistentCars).</summary>
		internal static bool IsWorldLoaded()
		{
			var cs = CarSpawner.Instance;
			return WorldStreamingInit.IsLoaded && AStartGameData.carsAndJobsLoadingFinished && cs != null && !cs.PoolSetupInProgress;
		}

		private sealed class Driver : MonoBehaviour
		{
			private void LateUpdate()
			{
				if (spawners.Count == 0 || !IsWorldLoaded())
				{
					if (worldReady)
					{
						worldReady = false;		// Welt verlassen: zerstörte Bahnhöfe austragen
						spawners.RemoveWhere(x => x == null);
						groupLocos.Clear();
						blocked.Clear();
						forcedWhileLoading.RemoveWhere(x => x == null);
					}
					return;
				}

				// MP-Client: nur zählen (Anzeige), gespawnt wird beim Host
				bool canModify = Mp.CanModifyWorld;

				if (!worldReady)
				{
					worldReady = true;
					Recount();
					if (canModify)
					{
						Evaluate();
						// beim Laden zurückgehaltene Bahnhöfe freigeben (Vanilla-Zustand), außer sie sind gesperrt
						if (enteredRef != null)
							foreach (var s in forcedWhileLoading)
								if (s != null && !blocked.Contains(s))
									enteredRef(s) = false;
						forcedWhileLoading.Clear();
						Main.Info($"World loaded: {Count} / {Limit} locomotives, {spawners.Count} station spawners");
						LocoWarmUp.OnWorldReady();
					}
					else
					{
						Main.Info($"World loaded (multiplayer client): {Count} locomotives – station spawns are handled by the host");
					}
				}
				else if (Time.unscaledTime >= nextRecount)
				{
					Recount();
					if (canModify)
						Evaluate();
				}

				if (!canModify)
				{
					blocked.Clear();
					forcedWhileLoading.Clear();
					return;
				}

				HoldBlocked();		// jeden Frame: Vanilla setzt das Feld zurück, sobald der Spieler den Radius verlässt
			}
		}

		// =========================
		// PATCHES
		// =========================
		[HarmonyPatch(typeof(StationLocoSpawner), "Start")]
		private static class StationLocoSpawner_Start_Patch
		{
			private static void Postfix(StationLocoSpawner __instance) => Register(__instance);
		}

		[HarmonyPatch(typeof(CarSpawner), nameof(CarSpawner.SpawnCars))]
		private static class CarSpawner_SpawnCars_Patch
		{
			private static void Postfix(List<TrainCar> __result) => OnCarsSpawned(__result);
		}
	}
}
