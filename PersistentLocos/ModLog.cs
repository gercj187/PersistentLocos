//FILE:		ModLog.cs

using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace PersistentLocos
{
	// =========================
	// EIGENE LOGDATEI (Debug-Option "Eigene Logdatei")
	// =========================
	// ...\AppData\LocalLow\Altfuture\Derail Valley\PersistentLocos.log  (= Application.persistentDataPath)
	// Beim ersten Schreiben einer Spielsitzung wird die alte Datei zu PersistentLocos-prev.log (Vergleich zweier Runden).
	// Alle Logs stehen weiterhin zusätzlich in der Player.log.
	internal static class ModLog
	{
		private const string FileName = "PersistentLocos.log";
		private const string PrevFileName = "PersistentLocos-prev.log";

		private static readonly object gate = new object();
		private static string? dir;
		private static string version = "?";
		private static StreamWriter? writer;
		private static bool rotated;
		private static bool failed;

		/// <summary>Beim Laden der Mod (Hauptthread): Pfad merken. Datei wird erst beim ersten Eintrag angelegt.</summary>
		public static void Init(string modVersion)
		{
			version = modVersion ?? "?";
			try
			{
				dir = Application.persistentDataPath;
			}
			catch
			{
				dir = null;
			}
		}

		public static string FilePath => dir != null ? Path.Combine(dir, FileName) : FileName;

		public static void Write(string level, string msg)
		{
			if (!Main.FileLogOn)
			{
				if (writer != null)
					Close();
				return;
			}

			lock (gate)
			{
				if (failed)
					return;
				try
				{
					if (writer == null)
						Open();
					writer!.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " [" + level + "] " + msg);
				}
				catch (Exception e)
				{
					failed = true;		// nicht bei jedem Eintrag erneut versuchen
					Debug.LogWarning(Main.Tag + "Own log file disabled: " + e.Message);
				}
			}
		}

		private static void Open()
		{
			if (string.IsNullOrEmpty(dir))
				throw new IOException("persistentDataPath unknown");

			string path = Path.Combine(dir, FileName);
			if (!rotated)
			{
				rotated = true;
				string prev = Path.Combine(dir, PrevFileName);
				if (File.Exists(path))
				{
					if (File.Exists(prev))
						File.Delete(prev);
					File.Move(path, prev);
				}
			}

			var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
			writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
			writer.WriteLine("==== PersistentLocos v" + version + " – " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====");
		}

		/// <summary>Option ausgeschaltet: Datei schließen (wird beim nächsten Einschalten fortgesetzt).</summary>
		public static void Close()
		{
			lock (gate)
			{
				try
				{
					writer?.Dispose();
				}
				catch
				{
					// egal
				}
				writer = null;
			}
		}
	}
}
