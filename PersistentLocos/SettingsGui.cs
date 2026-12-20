//FILE:		SettingsGui.cs

using UnityEngine;
using UnityModManagerNet;

namespace PersistentLocos
{
	// =========================
	// EINSTELLUNGEN (UMM)
	// =========================
	// Wie bei allen eigenen Mods: gelbes "?" direkt hinter der Bezeichnung, Erklärungen nur im Tooltip
	// (eigenes Overlay über dem Mod Manager, deckend, in Spielsprache, nie aus dem Fenster ragend).
	// Debug-Optionen hinter dem Debug-Hauptschalter ganz unten rechts.
	// MP-Client: Einstellungen ausgeblendet, nur Überschrift mit "?" – die Werte kommen vom Host.
	// Alle Texte kommen aus UiText (Cache, nur bei Sprachwechsel bzw. geänderten Werten neu gebaut).
	internal static class SettingsGui
	{
		private const float LabelWidth = 380f, SliderWidth = 220f;

		public static void Draw(UnityModManager.ModEntry modEntry)
		{
			CaptureArea();
			bool changedBefore = GUI.changed;
			GUI.changed = false;

			if (Main.OldVersionInstalled)
			{
				Notice(UiText.Old, UiText.TipOld, Warning);
				GUILayout.Space(6);
			}

			if (Mp.IsClient)
			{
				// Einstellungen kommen vom Host → ausgeblendet, Erklärung nur im Tooltip
				Notice(UiText.MpClient, UiText.TipMpClient, Banner);
				GUILayout.Space(6);
				DrawDebug();
				DrawTooltip();
				GUI.changed |= changedBefore;		// Debug-Änderungen nicht als Gameplay-Änderung werten
				return;
			}

			var s = Main.LocalSettings;
			bool ready = LocoLimit.WorldReady;
			int count = LocoLimit.Count;

			// --- Lok-Limit ---
			GUILayout.BeginVertical("box");
			s.LocoLimit = IntSlider(UiText.Limit, s.LocoLimit, Settings.LimitMin, Settings.LimitMax,
				UiText.LimitValue.Get(s.LocoLimit, count, ready ? 1 : 0),
				UiText.TipLimit.Tip(ready ? count : -1, s.LocoLimit));
			GUILayout.EndVertical();
			GUILayout.Space(6);

			// --- Dauerhafter Schaden ---
			GUILayout.BeginVertical("box");
			s.enablePersistentDamage = Toggle(s.enablePersistentDamage, UiText.Damage, UiText.TipDamage);
			GUILayout.EndVertical();
			GUILayout.Space(6);

			bool both = s.enableUnownedServiceMultiplier && s.enableRepairWithoutLicense;
			double total = both ? (double)s.unownedServiceMultiplier * s.repairWithoutLicenseMultiplier : 0.0;

			// --- Aufschlag für fremde Loks ---
			GUILayout.BeginVertical("box");
			s.enableUnownedServiceMultiplier = Toggle(s.enableUnownedServiceMultiplier, UiText.Unowned, UiText.TipUnowned);
			if (s.enableUnownedServiceMultiplier)
			{
				float m = s.unownedServiceMultiplier;
				s.unownedServiceMultiplier = StepSlider(UiText.UnownedMult, m, Settings.UnownedMin, Settings.UnownedMax,
					UiText.UnownedValue.Get(m), UiText.TipUnownedMult.Tip(m, total));
			}
			GUILayout.EndVertical();
			GUILayout.Space(6);

			// --- Manueller Service ohne Lizenz ---
			GUILayout.BeginVertical("box");
			s.enableRepairWithoutLicense = Toggle(s.enableRepairWithoutLicense, UiText.NoLicense, UiText.TipNoLicense);
			if (s.enableRepairWithoutLicense)
			{
				float m = s.repairWithoutLicenseMultiplier;
				s.repairWithoutLicenseMultiplier = StepSlider(UiText.NoLicenseMult, m, Settings.NoLicenseMin, Settings.NoLicenseMax,
					UiText.NoLicenseValue.Get(m), UiText.TipNoLicenseMult.Tip(m, total));
			}
			GUILayout.EndVertical();

			bool gameplayChanged = GUI.changed;

			GUILayout.Space(6);
			DrawDebug();
			DrawTooltip();

			if (gameplayChanged)
				Main.SettingsChanged();		// kurz danach anwenden + als Host an alle Clients senden

			GUI.changed |= changedBefore;
		}

		// =========================
		// DEBUG (Hauptschalter ganz unten rechts)
		// =========================
		private static void DrawDebug()
		{
			var s = Main.LocalSettings;

			GUILayout.BeginHorizontal();
			GUILayout.FlexibleSpace();
			s.showDebug = GUILayout.Toggle(s.showDebug, UiText.Debug, GUILayout.ExpandWidth(false));
			GUILayout.EndHorizontal();

			if (!s.showDebug)
				return;

			GUILayout.BeginVertical("box");
			s.enableLogging = Toggle(s.enableLogging, UiText.DebugLog, UiText.TipDebugLog);
			bool fileBefore = s.ownLogFile;
			s.ownLogFile = Toggle(s.ownLogFile, UiText.DebugFile, UiText.TipDebugFile);
			if (fileBefore && !s.ownLogFile)
				ModLog.Close();

			GUILayout.Space(4);
			if (LocoLimit.WorldReady)
				GUILayout.Label(UiText.DebugStatus.Get(LocoLimit.Count, LocoLimit.Limit, LocoLimit.SpawnerCount, LocoLimit.BlockedCount));
			else
				GUILayout.Label(UiText.DebugNotLoaded);
			GUILayout.Label(UiText.DebugLo);
			GUILayout.Label(Mp.IsClient ? UiText.RoleClient : (Mp.IsHost ? UiText.RoleHost : UiText.RoleOff));
			GUILayout.EndVertical();
		}

		// =========================
		// GUI-HELFER (wie LongerLoadingDelay / CareerRework)
		// =========================
		private static GUIStyle? tipIconStyle, bannerStyle, warningStyle, valueStyle;

		private static GUIStyle Banner => bannerStyle ??= new GUIStyle(GUI.skin.label)
		{
			richText = true,
			wordWrap = false,
			normal = { textColor = new Color(1f, 0.8f, 0.3f) }
		};

		private static GUIStyle Warning => warningStyle ??= new GUIStyle(GUI.skin.label)
		{
			richText = true,
			wordWrap = false,
			normal = { textColor = new Color(1f, 0.35f, 0.3f) }
		};

		// Wert hinter dem Slider, mit etwas Abstand (statt " " + Text in jedem Frame)
		private static GUIStyle ValueStyle => valueStyle ??= new GUIStyle(GUI.skin.label) { margin = new RectOffset(10, 4, 4, 4) };

		// "?" mit Tooltip – direkt hinter der Bezeichnung (GUIContent kommt fertig aus UiText)
		private static void Tip(GUIContent tip)
		{
			if (tip == null || string.IsNullOrEmpty(tip.tooltip))
				return;

			tipIconStyle ??= new GUIStyle(GUI.skin.label)
			{
				fontStyle = FontStyle.Bold,
				normal = { textColor = new Color(1f, 0.8f, 0.3f) }
			};

			bool enabledBefore = GUI.enabled;
			GUI.enabled = true;
			GUILayout.Label(tip, tipIconStyle, GUILayout.ExpandWidth(false));
			GUI.enabled = enabledBefore;
		}

		// Hinweis-Zeile: fette Überschrift + "?" (Erklärung nur im Tooltip, kein dauerhafter Text)
		private static void Notice(string title, GUIContent tip, GUIStyle style)
		{
			GUILayout.BeginVertical("box");
			GUILayout.BeginHorizontal();
			GUILayout.Label(title, style, GUILayout.ExpandWidth(false));
			Tip(tip);
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			GUILayout.EndVertical();
		}

		private static bool Toggle(bool value, string label, GUIContent tip)
		{
			GUILayout.BeginHorizontal();
			value = GUILayout.Toggle(value, label, GUILayout.ExpandWidth(false));
			Tip(tip);
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			return value;
		}

		// Zeile: [Bezeichnung ?] (feste Breite)  [Slider]  Wert
		private static void SliderLabel(string label, GUIContent tip)
		{
			GUILayout.BeginHorizontal(GUILayout.Width(LabelWidth));
			GUILayout.Label(label, GUILayout.ExpandWidth(false));
			Tip(tip);
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
		}

		private static int IntSlider(string label, int value, int min, int max, string valueText, GUIContent tip)
		{
			GUILayout.BeginHorizontal();
			SliderLabel(label, tip);
			float raw = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(SliderWidth));
			GUILayout.Label(valueText, ValueStyle, GUILayout.ExpandWidth(false));
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			return Mathf.Clamp(Mathf.RoundToInt(raw), min, max);
		}

		// 0,5er-Schritte
		private static float StepSlider(string label, float value, float min, float max, string valueText, GUIContent tip)
		{
			GUILayout.BeginHorizontal();
			SliderLabel(label, tip);
			float raw = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(SliderWidth));
			GUILayout.Label(valueText, ValueStyle, GUILayout.ExpandWidth(false));
			GUILayout.FlexibleSpace();
			GUILayout.EndHorizontal();
			return Settings.Step(raw, min, max, value);
		}

		// =========================
		// TOOLTIP (Lösung aus CareerRework: Overlay-Fenster über dem Mod Manager)
		// =========================
		private static Rect areaScreen;
		private static System.Reflection.FieldInfo? ummWindowRect;
		private static System.Reflection.PropertyInfo? ummInstance;
		private static bool ummSearched;

		/// <summary>Erster Aufruf in Draw: Breite/Lage des Settings-Bereichs merken.</summary>
		private static void CaptureArea()
		{
			Rect r = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true));
			if (Event.current.type != EventType.Repaint)
				return;
			Vector2 tl = GUIUtility.GUIToScreenPoint(new Vector2(r.x, r.y));
			areaScreen = new Rect(tl.x, tl.y, r.width, 0f);
		}

		/// <summary>Fensterrechteck des Mod Managers (gleicher Koordinatenraum), sonst ganzer Bildschirm.</summary>
		private static Rect UmmWindow()
		{
			try
			{
				if (!ummSearched)
				{
					ummSearched = true;
					const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
						System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
					var t = typeof(UnityModManager.UI);
					ummWindowRect = t.GetField("mWindowRect", all) ?? t.GetField("windowRect", all);
					ummInstance = t.GetProperty("Instance", all);
				}
				var ui = ummInstance?.GetValue(null, null);
				if (ummWindowRect != null && ui != null && ummWindowRect.GetValue(ui) is Rect w && w.width > 10f && w.height > 10f)
					return w;
			}
			catch
			{
				// ganzer Bildschirm
			}
			float sy = Mathf.Abs(GUI.matrix.m11) > 0.0001f ? GUI.matrix.m11 : 1f;
			float sx = Mathf.Abs(GUI.matrix.m00) > 0.0001f ? GUI.matrix.m00 : 1f;
			return new Rect(0f, 0f, Screen.width / sx, Screen.height / sy);
		}

		// Letzter Aufruf in Draw: Tooltip ans Overlay geben und leeren (sonst zeigt UMM ihn zusätzlich)
		private static void DrawTooltip()
		{
			string tip = GUI.tooltip;
			if (Event.current.type != EventType.Repaint)
				return;
			GUI.tooltip = string.Empty;
			if (string.IsNullOrEmpty(tip))
				return;

			Vector2 mouse = GUIUtility.GUIToScreenPoint(Event.current.mousePosition);
			Rect win = UmmWindow();
			float xMin = Mathf.Max(areaScreen.xMin, win.xMin), xMax = Mathf.Min(areaScreen.xMax, win.xMax);
			if (areaScreen.width <= 10f || xMax - xMin < 200f) { xMin = win.xMin; xMax = win.xMax; }
			var area = new Rect(xMin, win.yMin, xMax - xMin, win.height);
			TooltipOverlay.Show(tip, mouse, area, GUI.matrix, GUI.skin);
		}
	}
}
