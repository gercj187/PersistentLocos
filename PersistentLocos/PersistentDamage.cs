//FILE:		PersistentDamage.cs

using System;
using System.Collections.Generic;
using System.Reflection;
using DV.ServicePenalty;
using DV.Utils;
using HarmonyLib;

namespace PersistentLocos
{
	// =========================
	// DAUERHAFTER SCHADEN
	// =========================
	// Mit "Dauerhafter Schaden": Loks erzeugen keine Gebühren beim Career Manager und werden nicht automatisch
	// instand gesetzt. Schaden, Treibstoff usw. bleiben an der Lok, bis sie an einer Werkstatt bezahlt werden.
	// Die Einstellung wird bei jedem Aufruf gelesen (im MP gilt der Wert des Hosts).
	internal static class PersistentDamage
	{
		private static bool On => Main.Settings.enablePersistentDamage;

		// Lok verschwindet: Schuld NICHT für den Career Manager vormerken, sondern austragen
		[HarmonyPatch(typeof(LocoDebtController), nameof(LocoDebtController.StageLocoDebtOnLocoDestroy))]
		private static class StageOnDestroy_Patch
		{
			private static bool Prefix(LocoDebtController __instance, LocoDebtTrackerBase locoDebtTrackerToStage)
			{
				if (!On)
					return true;

				try
				{
					int idx = __instance.trackedLocosDebts.FindIndex(d => d.locoDebtTracker == locoDebtTrackerToStage);
					if (idx != -1)
					{
						var existing = __instance.trackedLocosDebts[idx];
						__instance.trackedLocosDebts.RemoveAt(idx);
						SingletonBehaviour<CareerManagerDebtController>.Instance.UnregisterDebt(existing);
						existing.UpdateDebtState();
					}

					locoDebtTrackerToStage?.TurnOffDebtSources();
				}
				catch (Exception e)
				{
					Main.Log("StageLocoDebtOnLocoDestroy: " + e.Message);
				}

				Main.Log("Loco debt on destroy not staged (persistent damage).");
				return false;
			}
		}

		// Beim Laden: bereits vorgemerkte Lok-Schulden aus dem Spielstand entfernen
		[HarmonyPatch(typeof(LocoDebtController), nameof(LocoDebtController.LoadDestroyedLocosDebtsSaveData))]
		private static class LoadDestroyedDebts_Patch
		{
			private static void Postfix(LocoDebtController __instance)
			{
				if (!On)
					return;

				try
				{
					__instance.ClearLocoDebts();
					Main.Log("Staged loco debts from the savegame cleared (persistent damage).");
				}
				catch (Exception e)
				{
					Main.Log("ClearLocoDebts: " + e.Message);
				}
			}
		}

		// Gesamtpreis der Lok-/Tender-Schulden = 0 (Career Manager, LocoOwnership-Kaufprüfung usw.)
		[HarmonyPatch]
		private static class LocoDebtTotalPrice_Patch
		{
			private static readonly List<MethodBase> targets = new List<MethodBase>();
			private static bool searched;

			// Harmony ruft Prepare mehrmals auf → nur einmal suchen
			private static bool Prepare()
			{
				if (searched)
					return targets.Count > 0;
				searched = true;

				var baseType = typeof(DisplayableDebt);
				Type[] types;
				try
				{
					types = baseType.Assembly.GetTypes();
				}
				catch (ReflectionTypeLoadException e)
				{
					var list = new List<Type>();
					foreach (var t in e.Types)
						if (t != null)
							list.Add(t);
					types = list.ToArray();
				}

				foreach (var t in types)
				{
					if (t == null || t == baseType || !baseType.IsAssignableFrom(t))
						continue;

					string n = (t.FullName ?? t.Name).ToLowerInvariant();
					if (!n.Contains("loco") && !n.Contains("tender"))
						continue;

					// GetMethod statt AccessTools.Method: kein Log-Eintrag für Typen ohne eigene Methode
					var m = t.GetMethod("GetTotalPrice", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
						null, Type.EmptyTypes, null);
					if (m != null && !m.IsAbstract)
						targets.Add(m);
				}

				Main.Log($"Persistent damage: {targets.Count} loco debt price method(s) found.");
				return targets.Count > 0;
			}

			private static IEnumerable<MethodBase> TargetMethods() => targets.ToArray();

			private static bool Prefix(ref float __result)
			{
				if (!On)
					return true;
				__result = 0f;
				return false;
			}
		}
	}
}
