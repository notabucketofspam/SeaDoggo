using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Networking;

namespace SeaDoggo
{
	[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
	public sealed class SeaDoggoPlugin : BaseUnityPlugin
	{
		public const string PluginGuid = "notabucketofspam.seadoggo";
		public const string PluginName = "SeaDoggo";
		public const string PluginVersion = "1.0.0";

		private static readonly Dictionary<string, AudioType> SupportedExtensions =
				new Dictionary<string, AudioType>(StringComparer.OrdinalIgnoreCase)
				{
								{ ".ogg", AudioType.OGGVORBIS },
								{ ".wav", AudioType.WAV }
				};

		private Harmony _harmony;

		internal static ManualLogSource Log { get; private set; }
		internal static ConfigEntry<bool> DebugLogClipNames { get; private set; }
		internal static ConfigEntry<string> TargetNameFilter { get; private set; }
		internal static AudioClip[] CustomClips { get; private set; } = Array.Empty<AudioClip>();

		private void Awake()
		{
			Log = Logger;

			DebugLogClipNames = Config.Bind(
					"Debug",
					"DebugLogClipNames",
					false,
					"Log ZSFX GameObject and AudioClip names whenever they match 'seal' (or all ZSFX instances when TargetNameFilter is empty).");

			TargetNameFilter = Config.Bind(
					"General",
					"TargetNameFilter",
					"seal",
					"Case-insensitive substring matched against ZSFX GameObject names and AudioClip names to replace with custom clips.");

			_harmony = new Harmony(PluginGuid);
			_harmony.PatchAll(typeof(ZsfxAwakePatch));

			string pluginDir = Path.GetDirectoryName(Info.Location);
			string soundsDir = string.IsNullOrEmpty(pluginDir)
					? string.Empty
					: Path.Combine(pluginDir, "sounds");

			StartCoroutine(LoadCustomClipsCoroutine(soundsDir));
		}

		private void OnDestroy()
		{
			_harmony?.UnpatchSelf();
		}

		private IEnumerator LoadCustomClipsCoroutine(string soundsDir)
		{
			if (string.IsNullOrEmpty(soundsDir) || !Directory.Exists(soundsDir))
			{
				Log.LogWarning($"Sounds directory not found: '{soundsDir}'. No custom clips loaded.");
				yield break;
			}

			string[] audioFiles = Directory.GetFiles(soundsDir)
					.Where(path => SupportedExtensions.ContainsKey(Path.GetExtension(path)))
					.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
					.ToArray();

			if (audioFiles.Length == 0)
			{
				Log.LogWarning($"No .ogg or .wav files found in '{soundsDir}'.");
				yield break;
			}

			List<AudioClip> loadedClips = new List<AudioClip>(audioFiles.Length);

			foreach (string filePath in audioFiles)
			{
				string extension = Path.GetExtension(filePath);
				if (!SupportedExtensions.TryGetValue(extension, out AudioType audioType))
				{
					continue;
				}

				string fileUri = new Uri(filePath).AbsoluteUri;
				using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(fileUri, audioType))
				{
					yield return request.SendWebRequest();

					if (request.result != UnityWebRequest.Result.Success)
					{
						Log.LogError($"Failed to load audio clip '{filePath}': {request.error}");
						continue;
					}

					AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
					if (clip == null)
					{
						Log.LogError($"Loaded null AudioClip for '{filePath}'.");
						continue;
					}

					clip.name = Path.GetFileNameWithoutExtension(filePath);
					loadedClips.Add(clip);
				}
			}

			CustomClips = loadedClips.ToArray();
			Log.LogInfo($"Loaded {CustomClips.Length} custom audio clip(s) from '{soundsDir}'.");
		}

		[HarmonyPatch(typeof(ZSFX), nameof(ZSFX.Awake))]
		private static class ZsfxAwakePatch
		{
			[HarmonyPostfix]
			private static void Postfix(ZSFX __instance)
			{
				if (__instance == null)
				{
					return;
				}

				string objectName = __instance.gameObject != null ? __instance.gameObject.name : string.Empty;
				AudioClip[] originalClips = __instance.m_audioClips;
				string filter = TargetNameFilter?.Value?.Trim() ?? string.Empty;

				if (DebugLogClipNames != null && DebugLogClipNames.Value && ShouldDebugLog(objectName, originalClips, filter))
				{
					LogClipDetails(objectName, originalClips);
				}

				if (string.IsNullOrEmpty(filter) || CustomClips.Length == 0)
				{
					return;
				}

				if (MatchesFilter(objectName, originalClips, filter))
				{
					__instance.m_audioClips = CustomClips;
				}
			}
		}

		private static bool ShouldDebugLog(string objectName, AudioClip[] clips, string filter)
		{
			if (string.IsNullOrEmpty(filter))
			{
				return true;
			}

			return MatchesFilter(objectName, clips, "seal") || MatchesFilter(objectName, clips, filter);
		}

		private static bool MatchesFilter(string objectName, AudioClip[] clips, string filter)
		{
			if (ContainsIgnoreCase(objectName, filter))
			{
				return true;
			}

			if (clips == null)
			{
				return false;
			}

			for (int i = 0; i < clips.Length; i++)
			{
				if (clips[i] != null && ContainsIgnoreCase(clips[i].name, filter))
				{
					return true;
				}
			}

			return false;
		}

		private static bool ContainsIgnoreCase(string source, string value)
		{
			return !string.IsNullOrEmpty(source)
					&& !string.IsNullOrEmpty(value)
					&& source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static void LogClipDetails(string objectName, AudioClip[] clips)
		{
			string clipNames = (clips == null || clips.Length == 0)
					? "<none>"
					: string.Join(", ", clips.Select(c => c != null ? c.name : "<null>"));

			Log?.LogInfo($"ZSFX '{objectName}' m_audioClips: [{clipNames}]");
		}
	}
}
