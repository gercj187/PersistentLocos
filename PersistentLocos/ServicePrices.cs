//FILE:		ServicePrices.cs

using System;
using System.Collections.Generic;
using System.Reflection;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using DV.Utils;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace PersistentLocos
{
	// =========================
	// WERKSTATT (PITSTOP): AUFSCHLÄGE + REPARATUR OHNE LIZENZ
	// =========================
	// Aufschlag direkt an der Quelle: LocoResourceModule.UpdateResourcePricePerUnit (wie TrainServiceRework).
	// Anzeige und Abrechnung nutzen denselben Stückpreis → kein doppelter Aufschlag mehr (früher: Stückpreis UND
	// GetTotalPrice multipliziert), kein veralteter "Originalpreis" beim Lokwechsel, keine Reflection pro Frame und
	// kein Patch auf CashRegisterModule.GetTotalPrice (traf jede Ladenkasse → AccessTools-Log-Spam "targetCar").
	//
	//   Fremde Lok (nicht eigen, siehe Ownership)      → × Aufschlag "nicht eigene Loks"
	//   Lizenz "Manueller Service" fehlt               → × Aufschlag "ohne Lizenz"
	//   beides                                         → beide Faktoren multipliziert
	// Gilt für Loks und Tender. Im MP rechnet jeder Rechner mit den Werten des Hosts.
	internal static class ServicePrices
	{
		// =========================
		// FAKTOR
		// =========================
		public static bool HasManualServiceLicense()
		{
			try
			{
				var lm = SingletonBehaviour<LicenseManager>.Instance;
				return lm == null || lm.IsGeneralLicenseAcquired(GeneralLicenseType.ManualService.ToV2());
			}
			catch
			{
				return true;		// unbekannt → kein Aufschlag
			}
		}

		public static float Multiplier(TrainCar car)
		{
			var s = Main.Settings;
			float m = 1f;
			if (s.enableUnownedServiceMultiplier && !Ownership.IsOwned(car))
				m *= Math.Max(1f, s.unownedServiceMultiplier);
			if (s.enableRepairWithoutLicense && !HasManualServiceLicense())
				m *= Math.Max(1f, s.repairWithoutLicenseMultiplier);
			return m;
		}

		// Letzter Preis pro Modul: kommt derselbe (schon erhöhte) Preis erneut herein, nicht nochmal multiplizieren
		private struct LastPrice
		{
			public TrainCar Car;
			public float In, Out;
		}

		private static readonly Dictionary<LocoResourceModule, LastPrice> last = new Dictionary<LocoResourceModule, LastPrice>();

		[HarmonyPatch(typeof(LocoResourceModule), nameof(LocoResourceModule.UpdateResourcePricePerUnit))]
		private static class UpdateResourcePricePerUnit_Patch
		{
			[HarmonyPriority(Priority.Last)]		// nach Preis-Korrekturen anderer Mods (z. B. TrainServiceRework)
			private static void Prefix(LocoResourceModule __instance, TrainCar trainCar, ref float newPricePerUnit)
			{
				try
				{
					var s = Main.Settings;
					if (__instance == null || (!s.enableUnownedServiceMultiplier && !s.enableRepairWithoutLicense))
						return;
					if (!Persistence.IsLocoOrTender(trainCar))
						return;
					if (float.IsNaN(newPricePerUnit) || float.IsInfinity(newPricePerUnit) || newPricePerUnit <= 0f)
						return;

					float input = newPricePerUnit;
					if (last.TryGetValue(__instance, out var lp) && lp.Car == trainCar && Mathf.Abs(lp.Out - input) < 0.0005f && lp.Out != lp.In)
						input = lp.In;		// unser eigener Preis kommt zurück → vom Grundpreis aus rechnen

					if (last.Count > 256)
						last.Clear();		// Module aus alten Spielsitzungen

					float m = Multiplier(trainCar);
					float result = m > 1.0001f ? input * m : input;
					last[__instance] = new LastPrice { Car = trainCar, In = input, Out = result };
					newPricePerUnit = result;
				}
				catch
				{
					// Vanilla-Preis
				}
			}
		}

		// =========================
		// ANZEIGE AKTUALISIEREN (Einstellung, Lizenz oder Besitz geändert)
		// =========================
		private static bool refreshPending;
		private static float refreshAt;

		/// <summary>Preise der Loks, die gerade in einer Werkstatt stehen, demnächst neu berechnen lassen.</summary>
		public static void RequestRefresh()
		{
			refreshPending = true;
			refreshAt = Time.unscaledTime + 0.2f;
		}

		/// <summary>Jeden Frame aus Main.OnUpdate.</summary>
		internal static void Tick()
		{
			if (!refreshPending || Time.unscaledTime < refreshAt)
				return;
			refreshPending = false;
			RefreshPitStops();
		}

		private static readonly Dictionary<string, MethodInfo[]> methodCache = new Dictionary<string, MethodInfo[]>();
		private static bool refreshWarned;

		private static void RefreshPitStops()
		{
			if (!LocoLimit.IsWorldLoaded())
				return;

			int refreshed = 0;
			foreach (var st in UnityEngine.Object.FindObjectsOfType<PitStopStation>())
			{
				try
				{
					var pit = st != null ? st.pitstop : null;
					if (pit == null || !pit.IsCarInPitStop())
						continue;
					var car = pit.SelectedCar;
					var indicators = st!.locoResourceModules;
					if (car == null || indicators == null)
						continue;

					// Vanilla-Methoden setzen die Stückpreise neu → unser Prefix rechnet den aktuellen Faktor ein
					Invoke(indicators, "UpdatePricesDependingOnLocoType", car);
					Invoke(indicators, "UpdateIndependentPrices", car);
					refreshed++;
				}
				catch (Exception e)
				{
					if (!refreshWarned)
					{
						refreshWarned = true;
						Main.Warn("Pit stop price refresh failed: " + (e.InnerException ?? e).Message);
					}
				}
			}

			if (refreshed > 0)
				Main.Log($"Pit stop prices refreshed ({refreshed} station(s))");
		}

		private static void Invoke(object target, string name, TrainCar car)
		{
			var t = target.GetType();
			string key = t.FullName + "." + name;
			if (!methodCache.TryGetValue(key, out var methods))
			{
				var list = new List<MethodInfo>();
				foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
					if (m.Name == name)
						list.Add(m);
				methods = list.ToArray();
				methodCache[key] = methods;
				if (methods.Length == 0)
					Main.Log($"{key} not found – pit stop prices update when the locomotive is selected again.");
			}

			foreach (var m in methods)
			{
				var pars = m.GetParameters();
				var args = new object?[pars.Length];
				bool ok = pars.Length > 0;
				for (int i = 0; i < pars.Length; i++)
				{
					var pt = pars[i].ParameterType;
					if (pt.IsAssignableFrom(typeof(TrainCar)))
						args[i] = car;
					else if (car.carLivery != null && pt.IsInstanceOfType(car.carLivery))
						args[i] = car.carLivery;
					else
					{
						ok = false;
						break;
					}
				}
				if (!ok)
					continue;
				m.Invoke(target, args);
				return;
			}
		}

		// =========================
		// REPARATUR OHNE LIZENZ
		// =========================
		// Der Pitstop erlaubt manuellen Service nur mit Lizenz (PitStop.isManualServiceLicenseAcquired).
		// Ist die Option an, setzen wir das Feld auf true (der Aufschlag oben gilt dann). Ausschalten wirkt sofort:
		// Feld zurück auf den echten Lizenzstand, Text wieder wie vorher – kein Neustart mehr nötig.
		private static readonly HashSet<PitStop> pits = new HashSet<PitStop>();
		private static readonly HashSet<PitStop> forced = new HashSet<PitStop>();
		private static readonly Dictionary<PitStop, string> originalText = new Dictionary<PitStop, string>();
		private static readonly List<PitStop> deadPits = new List<PitStop>();

		private static AccessTools.FieldRef<PitStop, bool>? licenseRef;
		private static FieldInfo? textField;
		private static PropertyInfo? titleProp;
		private static bool pitReflectionDone;

		private static void InitPitReflection()
		{
			if (pitReflectionDone)
				return;
			pitReflectionDone = true;

			const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
			var t = typeof(PitStop);
			if (t.GetField("isManualServiceLicenseAcquired", all)?.FieldType == typeof(bool))
				licenseRef = AccessTools.FieldRefAccess<PitStop, bool>("isManualServiceLicenseAcquired");
			else
				Main.Warn("PitStop.isManualServiceLicenseAcquired not found – 'manual service without license' does not work in this game version.");

			textField = t.GetField("manualServiceText", all);
			titleProp = t.GetProperty("MANUAL_SERVICE_TITLE", all);
		}

		private static void ApplyLicense(PitStop p)
		{
			if (p == null || licenseRef == null)
				return;

			if (Main.Settings.enableRepairWithoutLicense)
			{
				if (!licenseRef(p))
				{
					licenseRef(p) = true;
					forced.Add(p);
					SetTitle(p);
				}
			}
			else if (forced.Remove(p))
			{
				bool has = HasManualServiceLicense();
				licenseRef(p) = has;
				if (!has)
					RestoreText(p);
			}
		}

		private static TMP_Text? Text(PitStop p)
		{
			try
			{
				return textField?.GetValue(textField.IsStatic ? null : p) as TMP_Text;
			}
			catch
			{
				return null;
			}
		}

		private static void SetTitle(PitStop p)
		{
			try
			{
				var txt = Text(p);
				if (txt == null || titleProp == null)
					return;
				if (!originalText.ContainsKey(p))
					originalText[p] = txt.text ?? "";
				if (titleProp.GetValue(titleProp.GetGetMethod(true)?.IsStatic == true ? null : p) is string title)
					txt.text = title;
			}
			catch
			{
				// Text bleibt
			}
		}

		private static void RestoreText(PitStop p)
		{
			try
			{
				var txt = Text(p);
				if (txt != null && originalText.TryGetValue(p, out var t))
					txt.text = t;
				originalText.Remove(p);
			}
			catch
			{
				// Text bleibt
			}
		}

		private static void ApplyLicenseAll()
		{
			deadPits.Clear();
			foreach (var p in pits)
			{
				if (p == null)
					deadPits.Add(p!);
				else
					ApplyLicense(p);
			}
			foreach (var p in deadPits)
			{
				pits.Remove(p);
				forced.Remove(p);
				originalText.Remove(p);
			}
		}

		/// <summary>Wirksame Einstellungen geändert (GUI, Host-Werte, Verbindung getrennt).</summary>
		internal static void SettingsChanged()
		{
			ApplyLicenseAll();
			RequestRefresh();
		}

		[HarmonyPatch(typeof(PitStop), "Awake")]
		private static class PitStop_Awake_Patch
		{
			private static void Postfix(PitStop __instance)
			{
				InitPitReflection();
				pits.Add(__instance);
				ApplyLicense(__instance);
			}
		}

		// Vanilla liest den Lizenzstand beim Einfahren neu → vorher und nachher setzen
		[HarmonyPatch(typeof(PitStop), "OnTriggerEnter")]
		private static class PitStop_OnTriggerEnter_Patch
		{
			private static void Prefix(PitStop __instance) => ApplyLicense(__instance);
			private static void Postfix(PitStop __instance) => ApplyLicense(__instance);
		}

		// =========================
		// AUSLÖSER FÜR NEUE PREISE
		// =========================
		[HarmonyPatch(typeof(LicenseManager), nameof(LicenseManager.AcquireGeneralLicense))]
		private static class AcquireGeneralLicense_Patch
		{
			private static void Postfix() => RequestRefresh();
		}

		// LocoOwnership: Lok gekauft / verkauft (nur wenn LocoOwnership installiert ist)
		[HarmonyPatch]
		private static class LocoOwnership_OwnedChanged_Patch
		{
			private static readonly List<MethodBase> targets = new List<MethodBase>();
			private static bool searched;

			// Harmony ruft Prepare mehrmals auf → nur einmal suchen
			private static bool Prepare()
			{
				if (searched)
					return targets.Count > 0;
				searched = true;

				var t = Ownership.LoManager;
				if (t == null)
					return false;

				foreach (var name in new[] { "SetLocoToOwned", "UnsetLocoFromOwned" })
				{
					var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(TrainCar) }, null);
					if (m != null)
						targets.Add(m);
				}

				if (targets.Count == 0)
					Main.Log("LocoOwnership buy/sell methods not found – prices update when the locomotive is selected again.");
				return targets.Count > 0;
			}

			private static IEnumerable<MethodBase> TargetMethods() => targets.ToArray();

			private static void Postfix() => RequestRefresh();
		}
	}
}
