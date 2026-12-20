//FILE:		Settings.cs

using System;
using System.IO;
using UnityModManagerNet;

namespace PersistentLocos
{
	// =========================
	// EINSTELLUNGEN (Settings.xml im Mod-Ordner)
	// =========================
	// Feldnamen bleiben wie in den alten Versionen, damit vorhandene Settings.xml weiter gelten.
	// Spielrelevante Werte (Gameplay) gibt im Multiplayer der Host vor; sie werden beim Client NIE
	// in dessen Settings.xml gespeichert (Main.Settings ist dann eine Kopie nur im Speicher).
	// Debug-Werte sind immer lokal.
	[Serializable]
	public class Settings : UnityModManager.ModSettings
	{
		public const int LimitMin = 1, LimitMax = 100, LimitDefault = 31;		// 100: Platz für zusätzliche Spawner (z. B. aus TrackPlacer-Szenen)
		public const float UnownedMin = 1f, UnownedMax = 5f;
		public const float NoLicenseMin = 1.5f, NoLicenseMax = 10f;

		// ---------- Gameplay (Host gibt vor) ----------
		public int LocoLimit = LimitDefault;

		public bool enablePersistentDamage = true;

		public bool enableUnownedServiceMultiplier = true;
		public float unownedServiceMultiplier = 1.5f;

		public bool enableRepairWithoutLicense = true;
		public float repairWithoutLicenseMultiplier = 2.0f;

		// ---------- Debug (immer lokal) ----------
		public bool showDebug = false;		// Debug-Hauptschalter (unten rechts)
		public bool enableLogging = true;	// Debug-Logs – ab Installation an (Grundregel)
		public bool ownLogFile = true;		// zusätzlich eigene Logdatei – ab Installation an (Grundregel)

		// Stand der Log-Standardwerte. Ältere Settings.xml (bis 1.06) kennen das Feld nicht → 0 → einmalig
		// Debug-Logs und eigene Logdatei einschalten (früher war "Debug-Logs" standardmäßig aus).
		public int logDefaultsVersion = 0;
		private const int LogDefaultsCurrent = 1;

		public override void Save(UnityModManager.ModEntry modEntry)
		{
			Save(this, modEntry);
		}

		/// <summary>Werte in gültige Bereiche bringen (alte/handbearbeitete Settings.xml).</summary>
		public void Sanitize()
		{
			if (logDefaultsVersion < LogDefaultsCurrent)
			{
				enableLogging = true;
				ownLogFile = true;
				logDefaultsVersion = LogDefaultsCurrent;
			}

			LocoLimit = Clamp(LocoLimit, LimitMin, LimitMax);
			unownedServiceMultiplier = Step(unownedServiceMultiplier, UnownedMin, UnownedMax, 1.5f);
			repairWithoutLicenseMultiplier = Step(repairWithoutLicenseMultiplier, NoLicenseMin, NoLicenseMax, 2f);
		}

		private static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);

		/// <summary>Auf 0,5er-Schritte runden und begrenzen (NaN → Standard).</summary>
		internal static float Step(float v, float min, float max, float fallback)
		{
			if (float.IsNaN(v) || float.IsInfinity(v))
				v = fallback;
			v = (float)Math.Round(v * 2f, MidpointRounding.AwayFromZero) / 2f;
			return v < min ? min : (v > max ? max : v);
		}

		public Settings Clone() => (Settings)MemberwiseClone();

		// =========================
		// MULTIPLAYER (nur Gameplay-Werte)
		// =========================
		public void WriteGameplay(BinaryWriter w)
		{
			w.Write(LocoLimit);
			w.Write(enablePersistentDamage);
			w.Write(enableUnownedServiceMultiplier);
			w.Write(unownedServiceMultiplier);
			w.Write(enableRepairWithoutLicense);
			w.Write(repairWithoutLicenseMultiplier);
		}

		public void ReadGameplay(BinaryReader r)
		{
			LocoLimit = r.ReadInt32();
			enablePersistentDamage = r.ReadBoolean();
			enableUnownedServiceMultiplier = r.ReadBoolean();
			unownedServiceMultiplier = r.ReadSingle();
			enableRepairWithoutLicense = r.ReadBoolean();
			repairWithoutLicenseMultiplier = r.ReadSingle();
			Sanitize();
		}

		/// <summary>Gleiche Gameplay-Werte? (Änderungserkennung für Host-Broadcast)</summary>
		public bool SameGameplay(Settings o) =>
			o != null &&
			LocoLimit == o.LocoLimit &&
			enablePersistentDamage == o.enablePersistentDamage &&
			enableUnownedServiceMultiplier == o.enableUnownedServiceMultiplier &&
			Math.Abs(unownedServiceMultiplier - o.unownedServiceMultiplier) < 0.001f &&
			enableRepairWithoutLicense == o.enableRepairWithoutLicense &&
			Math.Abs(repairWithoutLicenseMultiplier - o.repairWithoutLicenseMultiplier) < 0.001f;
	}
}
