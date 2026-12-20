//FILE:		Persistence.cs

using DV.ThingTypes;
using HarmonyLib;

namespace PersistentLocos
{
	// =========================
	// LOKS BLEIBEN IN DER WELT
	// =========================
	internal static class Persistence
	{
		/// <summary>Loks und Tender werden nie als "unbenutzt" gelöscht.</summary>
		internal static bool IsLocoOrTender(TrainCar? car) =>
			car != null && (car.IsLoco || CarTypes.IsTender(car.carLivery));

		// Postfix statt Prefix: andere Mods sehen den Aufruf weiterhin, nur das Ergebnis wird für Loks/Tender "nein"
		[HarmonyPatch(typeof(UnusedTrainCarDeleter), "AreDeleteConditionsFulfilled")]
		private static class UnusedTrainCarDeleter_Patch
		{
			private static void Postfix(TrainCar trainCar, ref bool __result)
			{
				if (__result && IsLocoOrTender(trainCar))
					__result = false;
			}
		}

		// Der Lizenz-Sperrbereich (LocoZoneBlocker) setzt sonst die Bremsen der abgestellten Loks neu und
		// überschreibt damit die Handbremsen, die beim Abstellen/Speichern angezogen waren.
		[HarmonyPatch(typeof(LocoZoneBlocker), "SetBrakeValues")]
		private static class LocoZoneBlocker_SetBrakeValues_Patch
		{
			private static bool Prefix() => false;
		}
	}
}
