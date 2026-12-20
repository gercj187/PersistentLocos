//FILE:		Ownership.cs

using System;
using System.Reflection;

namespace PersistentLocos
{
	// =========================
	// EIGENE LOKS
	// =========================
	// Als "eigen" gelten (kein Aufschlag für fremde Loks):
	//   • Demonstratoren / Restaurations-Loks (uniqueCar bzw. LocoRestorationController)
	//   • selbst gespawnte Loks (playerSpawnedCar)
	//   • mit LocoOwnership gekaufte Loks (ab LO 1.7: Komponente LocoOwnershipController an der Lok)
	// LocoOwnership ist optional; gesucht wird ohne AccessTools (kein Log-Spam, wenn es fehlt).
	internal static class Ownership
	{
		private const string LoAssembly = "LocoOwnership";
		private const string LoControllerType = "LocoOwnership.OwnershipHandler.LocoOwnershipController";
		private const string LoManagerType = "LocoOwnership.OwnershipHandler.OwnedLocosManager";

		private static bool initDone;
		private static Type? loController, loManager;
		private static MethodInfo? restorationGetFor;

		/// <summary>LocoOwnership ist geladen und wird erkannt.</summary>
		public static bool LoDetected
		{
			get { Init(); return loController != null; }
		}

		/// <summary>OwnedLocosManager von LocoOwnership (für die Kauf-/Verkaufs-Patches), sonst null.</summary>
		public static Type? LoManager
		{
			get { Init(); return loManager; }
		}

		// Einmalig suchen: LocoOwnership steht in info.json unter LoadAfter und ist beim Laden dieser Mod
		// (PatchAll, UiText.Build) also schon geladen. Kein erneutes Suchen in OnGUI/Update.
		private static void Init()
		{
			if (initDone)
				return;
			initDone = true;
			FindLocoOwnership();
			FindRestoration();
		}

		private static void FindLocoOwnership()
		{
			try
			{
				foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
				{
					if (!string.Equals(asm.GetName().Name, LoAssembly, StringComparison.OrdinalIgnoreCase))
						continue;
					loController = asm.GetType(LoControllerType, false);
					loManager = asm.GetType(LoManagerType, false);
					break;
				}

				if (loController != null)
				{
					Main.Info("LocoOwnership detected – bought locomotives count as owned.");
				}
				else if (loManager != null)
				{
					Main.Warn("LocoOwnership found, but not its ownership component (unsupported version?) – bought locomotives may be charged as not owned.");
				}
			}
			catch (Exception e)
			{
				Main.Log("LocoOwnership detection failed: " + e.Message);
			}
		}

		private static void FindRestoration()
		{
			try
			{
				Type? rt = null;
				foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
				{
					string n = asm.GetName().Name ?? "";
					if (n != "Assembly-CSharp" && !n.StartsWith("DV.", StringComparison.Ordinal))
						continue;
					rt = asm.GetType("DV.LocoRestoration.LocoRestorationController", false) ?? asm.GetType("LocoRestorationController", false);
					if (rt != null)
						break;
				}
				restorationGetFor = rt?.GetMethod("GetForTrainCar", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(TrainCar) }, null);
			}
			catch
			{
				restorationGetFor = null;
			}
		}

		/// <summary>Lok gehört dem Spieler (siehe oben).</summary>
		public static bool IsOwned(TrainCar car)
		{
			if (car == null)
				return false;
			Init();

			if (car.uniqueCar || car.playerSpawnedCar)
				return true;

			if (loController != null && car.GetComponent(loController) != null)
				return true;

			if (restorationGetFor != null)
			{
				try
				{
					if (restorationGetFor.Invoke(null, new object[] { car }) != null)
						return true;
				}
				catch
				{
					// keine Restaurations-Lok
				}
			}

			return false;
		}
	}
}
