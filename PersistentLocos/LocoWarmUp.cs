//FILE:		LocoWarmUp.cs

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DV.ThingTypes;
using HarmonyLib;
using UnityEngine;

namespace PersistentLocos
{
	// =========================
	// START DER WELT
	// =========================
	// 1) Spawner nacheinander "aufwecken": Spawn-Radius kurz auf 25 km, damit der Spawner seine Loks spawnt,
	//    obwohl der Spieler weit weg ist – danach wieder der ORIGINALE Radius (früher fest 5 km gesetzt).
	//    Einzeln statt alle gleichzeitig, damit das Lok-Limit nach jedem Spawn neu zählt und nie überzogen wird.
	//    Reihenfolge: zufällig, zuerst eine Lok pro Bahnhof, dann die zweiten Gleise usw. (siehe BuildOrder).
	// 2) Neue Karriere: danach bei allen Loks und Tendern die Handbremse anziehen (früher fest nach 10 s).
	// Nur Einzelspieler/Host – ein MP-Client spawnt nichts.
	internal static class LocoWarmUp
	{
		private const float FarSqrDistance = 625000000f;		// 25 km²
		private const float WindowSeconds = 2f;					// MP prüft 1× pro Sekunde, Vanilla öfter

		private static bool newCareer;
		private static bool running;
		private static Runner? runner;

		/// <summary>Neue Karriere wird angelegt (Postfix PrepareNewSaveData).</summary>
		internal static void MarkNewCareer()
		{
			newCareer = true;
			Main.Log("New career – handbrakes will be applied after the stations have spawned their locomotives.");
		}

		/// <summary>Welt geladen und gezählt (aus LocoLimit).</summary>
		internal static void OnWorldReady()
		{
			if (!Mp.CanModifyWorld || running)
				return;

			if (runner == null)
			{
				var go = new GameObject("PersistentLocos.WarmUp");
				Object.DontDestroyOnLoad(go);
				runner = go.AddComponent<Runner>();
			}
			runner.StartCoroutine(WarmUp());
		}

		private static IEnumerator WarmUp()
		{
			running = true;
			yield return new WaitForSecondsRealtime(3f);

			int woken = 0, spawned = 0, before = LocoLimit.Count;
			var order = BuildOrder(out int stationCount);

			foreach (var s in order)
			{
				if (!LocoLimit.IsWorldLoaded() || !Mp.CanModifyWorld)
					break;
				if (s == null)
					continue;

				LocoLimit.Register(s);
				if (LocoLimit.Count >= LocoLimit.Limit)
					break;
				if (LocoLimit.IsBlocked(s) || LocoLimit.IsEntered(s))
					continue;		// gesperrt oder Spieler schon im Radius (dann hat der Spawner bereits gespawnt)

				int countBefore = LocoLimit.Count;
				float original = s.spawnLocoPlayerSqrDistanceFromTrack;
				s.spawnLocoPlayerSqrDistanceFromTrack = FarSqrDistance;
				woken++;

				// warten, bis gespawnt wurde (dann sofort weiter) – höchstens WindowSeconds
				// (Gleis schon belegt → der Spawner spawnt nichts, nach Ablauf weiter)
				float until = Time.realtimeSinceStartup + WindowSeconds;
				while (Time.realtimeSinceStartup < until && s != null && LocoLimit.Count == countBefore && LocoLimit.IsWorldLoaded())
					yield return new WaitForSecondsRealtime(0.1f);

				if (s != null)
					s.spawnLocoPlayerSqrDistanceFromTrack = original;
				if (LocoLimit.Count > countBefore)
				{
					spawned++;
					yield return new WaitForSecondsRealtime(0.2f);		// Tender/Folgewagen der Gruppe abwarten
				}
			}

			Main.Info($"Station warm-up done: {stationCount} stations, {woken} spawners checked, {spawned} spawned, locomotives {before} → {LocoLimit.Count} / {LocoLimit.Limit}");

			if (!LocoLimit.IsWorldLoaded())
				newCareer = false;		// Welt verlassen → nicht in einem anderen Spielstand nachholen

			if (newCareer && Mp.CanModifyWorld)
			{
				newCareer = false;
				yield return new WaitForSecondsRealtime(2f);
				ApplyHandbrakes();
			}

			running = false;
		}

		// =========================
		// REIHENFOLGE: zufällig, erst eine Lok pro Bahnhof
		// =========================
		// Jeder Spawner wird dem nächstgelegenen Bahnhof zugeordnet (StationController.allStations).
		// Runde 1: aus jedem Bahnhof ein Spawner, Bahnhöfe in zufälliger Reihenfolge.
		// Runde 2: der zweite Spawner jedes Bahnhofs (wieder zufällig gemischt) usw.
		// So bekommt bei einem kleinen Limit zuerst jeder Bahnhof eine Lok, verteilt über die ganze Karte,
		// und bei jedem neuen Spiel sind es andere.
		private static List<StationLocoSpawner> BuildOrder(out int stationCount)
		{
			var groups = new Dictionary<string, List<StationLocoSpawner>>();
			var stations = StationController.allStations;

			foreach (var s in Object.FindObjectsOfType<StationLocoSpawner>())
			{
				if (s == null)
					continue;

				string key = "spawner:" + s.GetInstanceID();		// kein Bahnhof gefunden → eigene Gruppe
				float best = float.MaxValue;
				if (stations != null)
				{
					Vector3 pos = s.transform.position;
					foreach (var st in stations)
					{
						if (st == null)
							continue;
						float d = (st.transform.position - pos).sqrMagnitude;
						if (d < best)
						{
							best = d;
							key = st.stationInfo != null && !string.IsNullOrEmpty(st.stationInfo.YardID)
								? st.stationInfo.YardID
								: "station:" + st.GetInstanceID();
						}
					}
				}

				if (!groups.TryGetValue(key, out var list))
					groups[key] = list = new List<StationLocoSpawner>();
				list.Add(s);
			}

			var rng = new System.Random();
			var lists = groups.Values.ToList();
			foreach (var l in lists)
				Shuffle(l, rng);

			var order = new List<StationLocoSpawner>();
			int maxPerStation = lists.Count > 0 ? lists.Max(l => l.Count) : 0;
			for (int round = 0; round < maxPerStation; round++)
			{
				var stationOrder = lists.Where(l => l.Count > round).ToList();
				Shuffle(stationOrder, rng);		// jede Runde neu gemischt
				foreach (var l in stationOrder)
					order.Add(l[round]);
			}

			stationCount = lists.Count;
			if (Main.DebugOn)
				Main.Log("Warm-up order: " + string.Join(", ", groups.Select(g => g.Key + "×" + g.Value.Count)));
			return order;
		}

		private static void Shuffle<T>(List<T> list, System.Random rng)
		{
			for (int i = list.Count - 1; i > 0; i--)
			{
				int j = rng.Next(i + 1);
				var tmp = list[i];
				list[i] = list[j];
				list[j] = tmp;
			}
		}

		// =========================
		// HANDBREMSEN (neue Karriere)
		// =========================
		private static void ApplyHandbrakes()
		{
			int targeted = 0, applied = 0, noBrake = 0, noHandbrake = 0, errors = 0;

			var cs = CarSpawner.Instance;
			if (cs == null || cs.AllCars == null)
				return;

			foreach (TrainCar car in cs.AllCars.ToArray())
			{
				if (car == null)
					continue;
				try
				{
					bool isLoco = car.IsLoco;
					if (!isLoco && !CarTypes.IsTender(car.carLivery))
						continue;
					targeted++;

					var bs = car.brakeSystem;
					if (bs == null) { noBrake++; continue; }
					if (!bs.hasHandbrake) { noHandbrake++; continue; }

					bs.SetHandbrakePosition(1f, true);
					applied++;

					var overrider = car.SimController?.controlsOverrider;
					if (overrider != null)
						overrider.skipGameLoadBrakeSetup = true;
				}
				catch (System.Exception e)
				{
					errors++;
					Main.Log($"Handbrake for {car.ID} failed: {e.Message}");
				}
			}

			Main.Info($"New career handbrakes: locos+tenders {targeted}, applied {applied}, no brake system {noBrake}, no handbrake {noHandbrake}, errors {errors}");
		}

		private sealed class Runner : MonoBehaviour { }

		// =========================
		// PATCHES
		// =========================
		[HarmonyPatch(typeof(StartGameData_NewCareer), "PrepareNewSaveData")]
		private static class NewCareer_Patch
		{
			private static void Postfix() => MarkNewCareer();
		}
	}
}
