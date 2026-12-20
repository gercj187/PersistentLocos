//FILE:		UiText.cs

using System;
using UnityEngine;

namespace PersistentLocos
{
	// =========================
	// TEXT-CACHE FÜR DIE SETTINGS-GUI (Grundregeln Abschnitt 5)
	// =========================
	// Statische Texte werden beim Start und bei Loc.LanguageChanged EINMAL gebaut, OnGUI liest nur noch diese Felder.
	// Texte mit Live-Werten (Lok-Zahl, Faktoren) formatiert LiveText nur neu, wenn sich ein Wert ändert.
	internal static class UiText
	{
		private const string Indent = "      ";

		// ---------- statisch ----------
		public static string Limit = "";
		public static string Damage = "";
		public static GUIContent TipDamage = GUIContent.none;
		public static string Unowned = "";
		public static GUIContent TipUnowned = GUIContent.none;
		public static string UnownedMult = "";
		public static string NoLicense = "";
		public static GUIContent TipNoLicense = GUIContent.none;
		public static string NoLicenseMult = "";

		public static string MpClient = "";
		public static GUIContent TipMpClient = GUIContent.none;
		public static string Old = "";
		public static GUIContent TipOld = GUIContent.none;

		public static string Debug = "";
		public static string DebugLog = "";
		public static GUIContent TipDebugLog = GUIContent.none;
		public static string DebugFile = "";
		public static GUIContent TipDebugFile = GUIContent.none;
		public static string DebugNotLoaded = "";
		public static string DebugLo = "";
		public static string RoleOff = "", RoleHost = "", RoleClient = "";

		// ---------- Live-Werte ----------
		/// <summary>a = Limit, b = Loks in der Welt, c = Welt geladen (1/0)</summary>
		public static readonly LiveText LimitValue = new LiveText((a, b, c, d) =>
			c > 0.5 ? Loc.T("gui.limit.value", (int)a, (int)b) : ((int)a).ToString());

		/// <summary>a = Loks in der Welt (−1 = unbekannt), b = Limit</summary>
		public static readonly LiveText TipLimit = new LiveText((a, b, c, d) =>
			Loc.T("tip.limit", a < 0 ? "–" : ((int)a).ToString(), (int)b));

		/// <summary>Faktor als Wert hinter dem Slider: a = Faktor</summary>
		public static readonly LiveText UnownedValue = new LiveText((a, b, c, d) => "x" + Loc.Factor((float)a));
		public static readonly LiveText NoLicenseValue = new LiveText((a, b, c, d) => "x" + Loc.Factor((float)a));

		/// <summary>a = Faktor, b = Gesamtfaktor beider Aufschläge (0 = nicht beide aktiv)</summary>
		public static readonly LiveText TipUnownedMult = new LiveText((a, b, c, d) =>
			Loc.T("tip.unowned.mult", Loc.Factor((float)a), Loc.Money(100.0 * a)) + Combined(b));

		public static readonly LiveText TipNoLicenseMult = new LiveText((a, b, c, d) =>
			Loc.T("tip.nolicense.mult", Loc.Factor((float)a), Loc.Money(100.0 * a)) + Combined(b));

		/// <summary>a = Loks, b = Limit, c = Spawner, d = gesperrt</summary>
		public static readonly LiveText DebugStatus = new LiveText((a, b, c, d) =>
			Loc.T("gui.debug.status", (int)a, (int)b, (int)c, (int)d));

		private static readonly LiveText[] live =
			{ LimitValue, TipLimit, UnownedValue, NoLicenseValue, TipUnownedMult, TipNoLicenseMult, DebugStatus };

		private static string Combined(double total) =>
			total > 0 ? Loc.T("tip.combined", Loc.Factor((float)total), Loc.Money(100.0 * total)) : "";

		private static GUIContent Tip(string text) => new GUIContent(" ?", text);

		private static string Bold(string key) => "<b>" + Loc.T(key) + "</b>\n" + Loc.T(key + ".text");

		/// <summary>Beim Start und bei Loc.LanguageChanged.</summary>
		public static void Build()
		{
			Limit = Loc.T("gui.limit");
			Damage = " " + Loc.T("gui.damage");
			TipDamage = Tip(Loc.T("tip.damage"));
			Unowned = " " + Loc.T("gui.unowned");
			TipUnowned = Tip(Loc.T("tip.unowned") + Loc.T(Ownership.LoDetected ? "tip.lo.on" : "tip.lo.off"));
			UnownedMult = Indent + Loc.T("gui.unowned.mult");
			NoLicense = " " + Loc.T("gui.nolicense");
			TipNoLicense = Tip(Loc.T("tip.nolicense"));
			NoLicenseMult = Indent + Loc.T("gui.nolicense.mult");

			MpClient = "<b>" + Loc.T("gui.mp.client") + "</b>";
			TipMpClient = Tip(Bold("gui.mp.client"));
			Old = "<b>" + Loc.T("gui.old") + "</b>";
			TipOld = Tip(Bold("gui.old"));

			Debug = " " + Loc.T("gui.debug");
			DebugLog = " " + Loc.T("gui.debug.log");
			TipDebugLog = Tip(Loc.T("tip.debug.log"));
			DebugFile = " " + Loc.T("gui.debug.file");
			TipDebugFile = Tip(Loc.T("tip.debug.file", ModLog.FilePath));
			DebugNotLoaded = Loc.T("gui.debug.notloaded");
			DebugLo = Loc.T("gui.debug.lo", Loc.T(Ownership.LoDetected ? "gui.lo.on" : "gui.lo.off"));
			RoleOff = Loc.T("gui.debug.mp", Loc.T("gui.mp.off"));
			RoleHost = Loc.T("gui.debug.mp", Loc.T("gui.mp.host"));
			RoleClient = Loc.T("gui.debug.mp", Loc.T("gui.mp.clientrole"));

			foreach (var l in live)
				l.Reset();
		}
	}

	/// <summary>Text mit bis zu vier Zahlenwerten – wird nur neu formatiert, wenn sich ein Wert ändert.</summary>
	internal sealed class LiveText
	{
		private readonly Func<double, double, double, double, string> format;
		private double a, b, c, d;
		private string? text;
		private GUIContent? tip;

		public LiveText(Func<double, double, double, double, string> format)
		{
			this.format = format;
		}

		public string Get(double a, double b = 0, double c = 0, double d = 0)
		{
			if (text != null && a == this.a && b == this.b && c == this.c && d == this.d)
				return text;
			this.a = a; this.b = b; this.c = c; this.d = d;
			tip = null;
			return text = format(a, b, c, d);
		}

		/// <summary>Als "?"-Tooltip (GUIContent wird ebenfalls nur bei Änderung neu angelegt).</summary>
		public GUIContent Tip(double a, double b = 0, double c = 0, double d = 0)
		{
			string t = Get(a, b, c, d);
			return tip ??= new GUIContent(" ?", t);
		}

		public void Reset()
		{
			text = null;
			tip = null;
		}
	}
}
