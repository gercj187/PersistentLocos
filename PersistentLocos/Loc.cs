//FILE:		Loc.cs

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using I2.Loc;
using Newtonsoft.Json.Linq;

namespace PersistentLocos
{
	// =========================
	// MEHRSPRACHIGKEIT (Grundregeln Abschnitt 5)
	// =========================
	// • Sprache = immer die Spielsprache, keine eigene Sprach-Einstellung.
	// • Texte liegen NUR in <Mod-Ordner>\lang\<code>.json (26 Dateien, UTF-8 ohne BOM) – nichts in der DLL.
	//   en.json ist die Referenz mit allen Keys; fehlt ein Key, gilt Englisch, sonst der Key selbst.
	// • Beim Start alle Dateien EINMAL lesen, Sprache EINMAL bestimmen, I2-Event abonnieren.
	// • Neu bestimmt wird nur, wenn der Spieler im Spiel die Sprache ändert (LocalizationManager.OnLocalizeEvent).
	// • T() ist eine reine Dictionary-Abfrage.
	public static class Loc
	{
		private static readonly Dictionary<string, Dictionary<string, string>> langs =
			new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
		private static Dictionary<string, string> english = new Dictionary<string, string>();
		private static Dictionary<string, string> current = new Dictionary<string, string>();
		private static bool subscribed;

		/// <summary>Aktiver Sprachcode (Dateiname in lang\).</summary>
		public static string Code { get; private set; } = "";

		/// <summary>Zahlenformat der aktiven Sprache (nur in Refresh gesetzt).</summary>
		public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

		/// <summary>Feuert nur, wenn sich die Sprache wirklich geändert hat.</summary>
		public static event Action? LanguageChanged;

		/// <summary>Alle Keys der Referenz (en.json).</summary>
		public static IEnumerable<string> Keys => english.Keys;

		public static void Init(string modPath)
		{
			LoadFiles(modPath);
			english = langs.TryGetValue("en", out var en) ? en : new Dictionary<string, string>();
			if (english.Count == 0)
				Main.Warn("lang\\en.json missing or empty – texts are shown as keys. Please reinstall the mod.");
			Refresh();

			if (!subscribed)
			{
				LocalizationManager.OnLocalizeEvent += Refresh;
				subscribed = true;
			}
		}

		public static void Shutdown()
		{
			if (subscribed)
			{
				LocalizationManager.OnLocalizeEvent -= Refresh;
				subscribed = false;
			}
		}

		/// <summary>Nur aus dem I2-Event (und einmal in Init) aufrufen – nie aus Update/OnGUI.</summary>
		public static void Refresh()
		{
			string code = ResolveCode();
			if (code == Code)
				return;							// nichts geändert → nichts tun

			Code = code;
			current = langs.TryGetValue(code, out var dict) ? dict : english;
			try { Culture = CultureInfo.GetCultureInfo(code); }
			catch { Culture = CultureInfo.InvariantCulture; }

			Main.Log("Language: " + code);
			LanguageChanged?.Invoke();
		}

		public static string T(string key)
		{
			if (current.TryGetValue(key, out var text))
				return text;
			if (english.TryGetValue(key, out var en))
				return en;
			return key;
		}

		public static string T(string key, params object[] args)
		{
			try { return string.Format(T(key), args); }
			catch (FormatException)
			{
				// kaputter Platzhalter in einer Sprachdatei → englischer Text
				try { return string.Format(english.TryGetValue(key, out var en) ? en : key, args); }
				catch (FormatException) { return key; }
			}
		}

		/// <summary>Faktor wie 1,5 (Dezimaltrennzeichen der Spielsprache).</summary>
		public static string Factor(float value) => value.ToString("0.0", Culture);

		/// <summary>Betrag ohne unnötige Nachkommastellen (150 bzw. 162,5).</summary>
		public static string Money(double value) => value.ToString("#,0.##", Culture);

		// immer die Spielsprache – keine eigene Mod-Sprache
		private static string ResolveCode()
		{
			string game = "";
			try { game = LocalizationManager.CurrentLanguageCode ?? ""; }
			catch { /* I2 noch nicht bereit */ }

			return Map(game);
		}

		// Spiel-Sprachcode → Dateiname in lang\ (feste Tabelle, nur hier, nie in T())
		private static string Map(string game)
		{
			if (string.IsNullOrEmpty(game))
				return "en";
			string g = game.Trim().Replace('_', '-').ToLowerInvariant();
			if (g.StartsWith("zh"))
				return g.Contains("tw") || g.Contains("hk") || g.Contains("mo") || g.Contains("hant") ? "zh-TW" : "zh-CN";
			if (g.StartsWith("pt"))
				return g.Contains("br") ? "pt-BR" : "pt-PT";
			if (g.StartsWith("nb") || g.StartsWith("nn"))
				return langs.ContainsKey("no") ? "no" : "en";
			string two = g.Length >= 2 ? g.Substring(0, 2) : g;
			return langs.ContainsKey(two) ? two : "en";
		}

		private static void LoadFiles(string modPath)
		{
			string dir = Path.Combine(modPath, "lang");
			if (!Directory.Exists(dir))
			{
				Main.Warn("lang folder missing – please reinstall the mod.");
				return;
			}

			foreach (string file in Directory.GetFiles(dir, "*.json"))
			{
				try
				{
					string code = Path.GetFileNameWithoutExtension(file);
					string json = File.ReadAllText(file, new UTF8Encoding(false)).TrimStart('\uFEFF');
					var dict = new Dictionary<string, string>();
					foreach (var p in JObject.Parse(json).Properties())
						dict[p.Name] = p.Value.ToString();
					langs[code] = dict;
				}
				catch (Exception e)
				{
					Main.Warn("Language file failed: " + Path.GetFileName(file) + " – " + e.Message);
				}
			}
			Main.Log($"{langs.Count} language files loaded");
		}
	}
}
