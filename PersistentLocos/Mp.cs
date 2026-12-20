//FILE:		Mp.cs

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityModManagerNet;

namespace PersistentLocos
{
	/// <summary>
	/// Schnittstelle zur optionalen PersistentLocos.Multiplayer.dll – nur einfache Typen, damit diese DLL
	/// keinen Verweis auf MultiplayerAPI braucht. Die Multiplayer-DLL implementiert sie und meldet sich über
	/// PersistentLocos.Multiplayer.Entry.Init() → Mp.Register(impl) an.
	/// </summary>
	public interface IMultiplayerBridge
	{
		/// <summary>Mit einem fremden Host verbunden.</summary>
		bool IsClient { get; }

		/// <summary>Eigene Multiplayer-Sitzung läuft (Host).</summary>
		bool IsHost { get; }

		/// <summary>Host → alle Clients: Zustand (Format bestimmt Mp.BuildState).</summary>
		void Broadcast(byte[] data);
	}

	// =========================
	// MULTIPLAYER (optional, Grundregeln Abschnitt 3)
	// =========================
	// Die Hauptmod referenziert MultiplayerAPI NICHT. Nur wenn die Multiplayer-Mod aktiv ist, wird
	// PersistentLocos.Multiplayer.dll (liegt im Mod-Ordner) geladen; sie enthält nur Paket, Anmeldung,
	// Senden/Empfangen und ruft für eingehende Daten die öffentlichen Methoden dieser Klasse auf.
	//
	// Modell: host-autoritativ
	//   Einzelspieler / Host → eigene Einstellungen, spawnt Bahnhofsloks (Lok-Limit), sendet seine Werte an alle Clients
	//   Client               → übernimmt die Gameplay-Werte des Hosts NUR IM SPEICHER (eigene Settings.xml bleibt
	//                          unverändert und gilt nach dem Trennen wieder), Einstellungen im Menü ausgeblendet
	// Ohne Multiplayer-Mod verhält sich alles exakt wie im Einzelspieler; die Zusatz-DLL wird nie angefasst.
	public static class Mp
	{
		private const string MultiplayerModId = "Multiplayer";
		private const string ApiAssemblyName = "MultiplayerAPI";
		private const string IntegrationDll = "PersistentLocos.Multiplayer.dll";
		private const string EntryTypeName = "PersistentLocos.Multiplayer.Entry";

		private const byte StateVersion = 1;

		private static IMultiplayerBridge? bridge;
		private static MethodInfo? entryInit;
		private static bool loadTried;
		private static bool loggedState;

		/// <summary>Mod-Id für SetModCompatibility (aus info.json).</summary>
		public static string ModId => Main.Mod?.Info?.Id ?? "PersistentLocos";

		/// <summary>Multiplayer-Anbindung aktiv.</summary>
		public static bool Available { get; private set; }

		/// <summary>Client hat die Einstellungen des Hosts erhalten.</summary>
		public static bool HasHostState { get; private set; }

		/// <summary>Mit einem fremden Host verbunden.</summary>
		public static bool IsClient
		{
			get
			{
				try { return bridge != null && bridge.IsClient; }
				catch { return false; }
			}
		}

		/// <summary>Eigene Multiplayer-Sitzung läuft (Host).</summary>
		public static bool IsHost
		{
			get
			{
				try { return bridge != null && bridge.IsHost; }
				catch { return false; }
			}
		}

		/// <summary>Darf die Welt verändern (Bahnhofsloks spawnen, Handbremsen): Einzelspieler oder Host.</summary>
		public static bool CanModifyWorld => !IsClient;

		// =========================
		// LADEN DER INTEGRATION
		// =========================
		/// <summary>true = fertig (aktiv oder kein Multiplayer), false = MultiplayerAPI noch nicht bereit → später erneut.</summary>
		public static bool Initialize(UnityModManager.ModEntry modEntry)
		{
			try
			{
				var multiplayer = UnityModManager.FindMod(MultiplayerModId);
				if (multiplayer == null || !multiplayer.Enabled)
				{
					LogOnce("Multiplayer available: False");
					return true;
				}

				bool apiLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == ApiAssemblyName);
				if (!apiLoaded)
					return false;		// Multiplayer-Mod lädt noch

				// Multiplayer-DLL nur EINMAL laden; nur Init wird wiederholt, solange die API noch nicht bereit ist
				if (!loadTried)
				{
					loadTried = true;
					string path = Path.Combine(modEntry.Path, IntegrationDll);
					if (!File.Exists(path))
					{
						Main.Warn(IntegrationDll + " not found – multiplayer sync disabled. Please reinstall the mod.");
						return true;
					}

					var asm = Assembly.LoadFrom(path);
					entryInit = asm.GetType(EntryTypeName)?.GetMethod("Init", BindingFlags.Public | BindingFlags.Static);
					if (entryInit == null)
					{
						Main.Warn(EntryTypeName + ".Init not found – multiplayer sync disabled.");
						return true;
					}
				}
				if (entryInit == null)
					return true;

				// Entry.Init() → Mp.Register(impl); false = MultiplayerAPI-Instanz noch nicht da
				bool ok = entryInit.Invoke(null, null) is bool b && b;
				if (!ok)
					return false;
				if (bridge == null)
				{
					Main.Warn("Multiplayer integration did not register – multiplayer sync disabled.");
					return true;
				}

				Available = true;
				Main.Info("Multiplayer available: True – host settings are synchronized.");
				return true;
			}
			catch (Exception e)
			{
				Main.Warn("Multiplayer integration failed: " + (e.InnerException ?? e).Message);
				bridge = null;
				entryInit = null;
				Available = false;
				return true;
			}
		}

		/// <summary>Aufruf aus PersistentLocos.Multiplayer.Entry.Init().</summary>
		public static void Register(IMultiplayerBridge impl)
		{
			bridge = impl;
		}

		private static void LogOnce(string msg)
		{
			if (loggedState)
				return;
			loggedState = true;
			Main.Info(msg);
		}

		// =========================
		// HOST: Einstellungen senden
		// =========================
		/// <summary>Host: aktuelle Gameplay-Werte sofort an alle Clients.</summary>
		public static void BroadcastSettings()
		{
			if (!Available || bridge == null || !IsHost)
				return;

			try
			{
				bridge.Broadcast(BuildState());
				Main.Log("MP: settings sent to all clients");
			}
			catch (Exception e)
			{
				Main.Warn("MP broadcast failed: " + e.Message);
			}
		}

		/// <summary>Host: Zustand für die Clients (auch für neu verbundene Spieler, aus der Multiplayer-DLL).</summary>
		public static byte[] BuildState()
		{
			using var ms = new MemoryStream();
			using var w = new BinaryWriter(ms);
			w.Write(StateVersion);
			Main.Settings.WriteGameplay(w);		// Host: Settings == LocalSettings
			w.Flush();
			return ms.ToArray();
		}

		// =========================
		// CLIENT: Einstellungen übernehmen (nur im Speicher)
		// =========================
		/// <summary>Client: Paket vom Host (aus der Multiplayer-DLL).</summary>
		public static void OnStateReceived(byte[] data)
		{
			if (data == null || data.Length == 0 || !IsClient)
				return;

			try
			{
				using var ms = new MemoryStream(data);
				using var r = new BinaryReader(ms);

				byte version = r.ReadByte();
				if (version != StateVersion)
				{
					Main.Warn($"MP: unknown settings version {version} (expected {StateVersion}) – host uses another PersistentLocos version");
					return;
				}

				Main.ApplyHostSettings(r);

				if (!HasHostState)
				{
					HasHostState = true;
					Main.Info("MP: settings received from host.");
				}
			}
			catch (Exception e)
			{
				Main.Warn("MP: settings could not be read: " + e.Message);
			}
		}

		/// <summary>Client getrennt / Hauptmenü (aus der Multiplayer-DLL).</summary>
		public static void OnClientStopped()
		{
			HasHostState = false;
			Main.RestoreLocalSettings();
		}
	}
}
