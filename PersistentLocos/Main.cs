//FILE:		Main.cs

using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityModManagerNet;

namespace PersistentLocos
{
	public static class Main
	{
		public const string Tag = "[PersistentLocos] ";

		public static UnityModManager.ModEntry Mod = null!;

		/// <summary>Eigene, gespeicherte Einstellungen (Settings.xml). Nur diese werden je gespeichert.</summary>
		public static Settings LocalSettings = null!;

		/// <summary>Wirksame Einstellungen: Einzelspieler/Host = LocalSettings, MP-Client = Kopie mit Host-Werten (nur im Speicher).</summary>
		public static Settings Settings = null!;

		private static Harmony? harmony;

		// =========================
		// LOG
		// =========================
		/// <summary>Debug-Logs an (immer die eigene, lokale Einstellung – auch als MP-Client).</summary>
		public static bool DebugOn => LocalSettings != null && LocalSettings.enableLogging;

		/// <summary>Zusätzliche eigene Logdatei (alle Meldungen der Mod, eigene Option im Debug-Bereich).</summary>
		public static bool FileLogOn => LocalSettings != null && LocalSettings.ownLogFile;

		/// <summary>Detail-Log, nur mit Debug-Logs. Teure Texte vorher mit DebugOn prüfen.</summary>
		public static void Log(string msg)
		{
			if (!DebugOn)
				return;
			Debug.Log(Tag + msg);
			ModLog.Write("DEBUG", msg);
		}

		/// <summary>Wichtige Meldung, immer.</summary>
		public static void Info(string msg)
		{
			Debug.Log(Tag + msg);
			ModLog.Write("INFO", msg);
		}

		public static void Warn(string msg)
		{
			Debug.LogWarning(Tag + msg);
			ModLog.Write("WARN", msg);
		}

		public static void Error(string msg)
		{
			Debug.LogError(Tag + msg);
			ModLog.Write("ERROR", msg);
		}

		// =========================
		// LOAD
		// =========================
		public static bool Load(UnityModManager.ModEntry modEntry)
		{
			Mod = modEntry;

			LocalSettings = UnityModManager.ModSettings.Load<Settings>(modEntry) ?? new Settings();
			LocalSettings.Sanitize();
			Settings = LocalSettings;

			ModLog.Init(modEntry.Info.Version);

			// Sprache: Dateien einmal lesen, Spielsprache einmal bestimmen, danach nur noch über das I2-Event
			Loc.Init(modEntry.Path);
			UiText.Build();
			Loc.LanguageChanged -= UiText.Build;
			Loc.LanguageChanged += UiText.Build;

			modEntry.OnGUI = SettingsGui.Draw;
			modEntry.OnSaveGUI = OnSaveGUI;
			modEntry.OnUpdate = OnUpdate;
			modEntry.OnLateUpdate = InitMultiplayer;		// erst wenn alle Mods geladen sind
			modEntry.OnUnload = Unload;

			// genau EIN PatchAll pro Spielsitzung (kein Unpatch/Repatch über OnToggle)
			if (harmony == null)
			{
				harmony = new Harmony(modEntry.Info.Id);
				harmony.PatchAll(Assembly.GetExecutingAssembly());
			}

			OldVersionInstalled = IsModActive("PersistentLocosMP");
			if (OldVersionInstalled)
				Warn("The old mod 'PersistentLocosMP' is installed as well – please remove it, PersistentLocos now contains the multiplayer support.");

			Info($"v{modEntry.Info.Version} loaded");
			return true;
		}

		/// <summary>Mod entladen (UMM): Sprach-Event abmelden, Patches entfernen.</summary>
		private static bool Unload(UnityModManager.ModEntry modEntry)
		{
			Loc.LanguageChanged -= UiText.Build;
			Loc.Shutdown();
			harmony?.UnpatchAll(modEntry.Info.Id);
			harmony = null;
			ModLog.Close();
			return true;
		}

		/// <summary>Alte separate MP-Version ist zusätzlich aktiv (würde alles doppelt patchen).</summary>
		public static bool OldVersionInstalled { get; private set; }

		private static bool IsModActive(string id)
		{
			try
			{
				var m = UnityModManager.FindMod(id);
				return m != null && m.Enabled;
			}
			catch
			{
				return false;
			}
		}

		// =========================
		// SPEICHERN / ÄNDERUNGEN
		// =========================
		private static void OnSaveGUI(UnityModManager.ModEntry modEntry)
		{
			LocalSettings.Sanitize();
			LocalSettings.Save(modEntry);		// nie Host-Werte: gespeichert wird nur LocalSettings
			SettingsChanged();
		}

		private static float applyAt = -1f;
		private static Settings? lastApplied;

		/// <summary>Einstellung geändert (GUI): kurz danach anwenden und als Host an die Clients senden.</summary>
		public static void SettingsChanged()
		{
			applyAt = Time.unscaledTime + 0.3f;		// Slider ziehen → nicht jeden Frame alles neu
		}

		private static void OnUpdate(UnityModManager.ModEntry modEntry, float dt)
		{
			ServicePrices.Tick();

			if (applyAt < 0f || Time.unscaledTime < applyAt)
				return;
			applyAt = -1f;

			// Client: eigene Gameplay-Werte sind gerade nicht wirksam (Host gibt vor)
			if (Mp.IsClient)
				return;

			bool gameplayChanged = lastApplied == null || !lastApplied.SameGameplay(Settings);
			lastApplied = Settings.Clone();
			if (!gameplayChanged)
				return;

			ApplyAll();
			Mp.BroadcastSettings();
		}

		// =========================
		// MULTIPLAYER
		// =========================
		private static float mpRetryAt;
		private static int mpTries;

		private static void InitMultiplayer(UnityModManager.ModEntry modEntry, float dt)
		{
			if (Time.unscaledTime < mpRetryAt)
				return;

			if (Mp.Initialize(modEntry))
				modEntry.OnLateUpdate = null;			// fertig (oder ohne Multiplayer)
			else if (++mpTries >= 30)
			{
				modEntry.OnLateUpdate = null;
				Warn("Multiplayer API did not become ready – multiplayer sync disabled.");
			}
			else
				mpRetryAt = Time.unscaledTime + 2f;		// MultiplayerAPI noch nicht bereit → in 2 s erneut
		}

		/// <summary>MP-Client: spielrelevante Werte vom Host übernehmen. Die eigene Settings.xml bleibt unangetastet.</summary>
		internal static void ApplyHostSettings(BinaryReader r)
		{
			var s = LocalSettings.Clone();
			s.ReadGameplay(r);
			Settings = s;
			lastApplied = s.Clone();
			ApplyAll();
			Log($"Host settings applied: limit {s.LocoLimit}, persistent damage {s.enablePersistentDamage}, " +
				$"unowned {s.enableUnownedServiceMultiplier} x{s.unownedServiceMultiplier}, " +
				$"no license {s.enableRepairWithoutLicense} x{s.repairWithoutLicenseMultiplier}");
		}

		/// <summary>Verbindung getrennt / Hauptmenü: wieder die eigenen Einstellungen.</summary>
		internal static void RestoreLocalSettings()
		{
			if (ReferenceEquals(Settings, LocalSettings))
				return;
			Settings = LocalSettings;
			lastApplied = LocalSettings.Clone();
			ApplyAll();
			Log("Local settings restored");
		}

		/// <summary>Wirksame Einstellungen überall anwenden (Lok-Limit, Pitstop-Lizenz, Preise).</summary>
		internal static void ApplyAll()
		{
			try
			{
				LocoLimit.SettingsChanged();
				ServicePrices.SettingsChanged();
			}
			catch (Exception e)
			{
				Warn("Applying settings failed: " + e.Message);
			}
		}
	}
}
