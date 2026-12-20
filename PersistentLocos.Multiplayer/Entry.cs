//FILE:		Entry.cs

using System;
using MPAPI;
using MPAPI.Interfaces;
using MPAPI.Interfaces.Packets;
using MPAPI.Types;

namespace PersistentLocos.Multiplayer
{
	// Einstellungen des Hosts als Byte-Block (Format bestimmt die Hauptmod, siehe PersistentLocos.Mp)
	public class PersistentLocosSettingsPacket : IPacket
	{
		public byte[] Data { get; set; } = Array.Empty<byte>();
	}

	// =========================
	// EINSTIEG (per Reflection aus PersistentLocos.Mp aufgerufen, nur wenn die Multiplayer-Mod aktiv ist)
	// =========================
	// Nur Paket, Anmeldung, Senden/Empfangen. Die eigentliche Logik bleibt in der Hauptmod:
	// eingehende Daten gehen an PersistentLocos.Mp.OnStateReceived / OnClientStopped.
	public static class Entry
	{
		private static Bridge? bridge;

		/// <summary>false = MultiplayerAPI noch nicht bereit (die Hauptmod versucht es später erneut).</summary>
		public static bool Init()
		{
			if (!MultiplayerAPI.IsMultiplayerLoaded || MultiplayerAPI.Instance == null)
				return false;
			if (bridge != null)
				return true;

			bridge = new Bridge();
			bridge.Start();
			Mp.Register(bridge);
			return true;
		}
	}

	/// <summary>Implementiert die Schnittstelle der Hauptmod (nur einfache Typen nach außen).</summary>
	internal sealed class Bridge : IMultiplayerBridge
	{
		private IServer? server;

		public void Start()
		{
			// Host und alle Clients brauchen die Mod (gleiche Regeln und Preise auf allen Rechnern)
			MultiplayerAPI.Instance.SetModCompatibility(Mp.ModId, MultiplayerCompatibility.All);

			MultiplayerAPI.ServerStarted += OnServerStarted;
			MultiplayerAPI.ServerStopped += OnServerStopped;
			MultiplayerAPI.ClientStarted += OnClientStarted;
			MultiplayerAPI.ClientStopped += OnClientStopped;

			// läuft bereits eine Sitzung? → sofort übernehmen
			if (MultiplayerAPI.Server != null)
				OnServerStarted(MultiplayerAPI.Server);
			if (MultiplayerAPI.Client != null)
				OnClientStarted(MultiplayerAPI.Client);

			Main.Log($"MP: API {MultiplayerAPI.LoadedApiVersion}, Multiplayer {MultiplayerAPI.MultiplayerVersion}");
		}

		// --- Rolle ---
		public bool IsClient
		{
			get
			{
				var api = MultiplayerAPI.Instance;
				return api != null && api.IsConnected && !api.IsHost;
			}
		}

		public bool IsHost
		{
			get
			{
				var api = MultiplayerAPI.Instance;
				return api != null && api.IsConnected && api.IsHost && server != null;
			}
		}

		// --- Host → alle Clients (nicht an den eigenen lokalen Client) ---
		public void Broadcast(byte[] data)
		{
			if (server == null || data == null)
				return;
			server.SendPacketToAll(new PersistentLocosSettingsPacket { Data = data }, true, true);
		}

		// =========================
		// EREIGNISSE
		// =========================
		private void OnServerStarted(IServer s)
		{
			if (ReferenceEquals(server, s))
				return;
			server = s;

			// Clients senden nichts – Registrierung nur, damit der Pakettyp bekannt ist
			s.RegisterPacket<PersistentLocosSettingsPacket>((packet, sender) => { });

			// Neu verbundener Spieler bekommt sofort die Einstellungen des Hosts
			s.OnPlayerReady += player =>
			{
				try
				{
					s.SendPacketToPlayer(new PersistentLocosSettingsPacket { Data = Mp.BuildState() }, player, true);
				}
				catch (Exception e)
				{
					Main.Log("MP: send to new player failed: " + e.Message);
				}
			};

			Main.Log("MP: server started → this instance is host");
		}

		private void OnServerStopped()
		{
			server = null;
		}

		private void OnClientStarted(IClient client)
		{
			client.RegisterPacket<PersistentLocosSettingsPacket>(packet =>
			{
				// der lokale Client des Hosts wertet nichts aus (Host hat die Werte selbst)
				if (IsHost)
					return;
				Mp.OnStateReceived(packet.Data);
			});
		}

		private void OnClientStopped()
		{
			Mp.OnClientStopped();
		}
	}
}
