using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Adds a "Bloom menu" switch to the game's own Gameplay settings page. It copies one of the page's toggle rows,
    /// strips everything from the copy that binds it to a game setting, and points it at our ShowBloomMenu setting.
    /// If the page layout is not what we expect it does nothing (the menu still has its hotkey).
    /// </summary>
    [HarmonyPatch(typeof(SettingsMenu), nameof(SettingsMenu.OpenMenu))]
    internal static class SettingsTogglePatch
    {
        private static bool logged;

        private static void Postfix(SettingsMenu __instance, SettingsMenuButton button)
        {
            try
            {
                GameObject sub = Traverse.Create(__instance).Field("currentSubmenu").GetValue<GameObject>();
                if (sub == null || button == null) return;
                string what = (button.name + " " + (button.MenuPrefab != null ? button.MenuPrefab.name : "")).ToLowerInvariant();
                if (!logged) { logged = true; SwarmPlugin.Log.LogInfo("Settings page opened: " + what); }
                if (!what.Contains("gameplay")) return;
                if (sub.transform.Find("BloomMenuToggle") != null) return;
                Toggle src = sub.GetComponentInChildren<Toggle>(true);
                if (src == null) { SwarmPlugin.Log.LogInfo("Gameplay settings: no toggle row to copy"); return; }
                // The row: walk up to the child of the layout list.
                Transform row = src.transform;
                while (row.parent != null && row.parent != sub.transform && row.parent.GetComponent<LayoutGroup>() == null) row = row.parent;
                bool was = row.gameObject.activeSelf;
                row.gameObject.SetActive(false); // so the copy wakes up only after it is stripped
                GameObject copy = UnityEngine.Object.Instantiate(row.gameObject, row.parent);
                row.gameObject.SetActive(was);
                copy.name = "BloomMenuToggle";
                foreach (MonoBehaviour mb in copy.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    string ns = mb.GetType().Namespace ?? "";
                    if (!ns.StartsWith("UnityEngine") && !ns.StartsWith("TMPro")) UnityEngine.Object.DestroyImmediate(mb);
                }
                Toggle t = copy.GetComponentInChildren<Toggle>(true);
                if (t == null) { UnityEngine.Object.Destroy(copy); return; }
                t.onValueChanged.RemoveAllListeners();
                for (int i = 0; i < t.onValueChanged.GetPersistentEventCount(); i++) t.onValueChanged.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                TMP_Text[] texts = copy.GetComponentsInChildren<TMP_Text>(true);
                if (texts.Length > 0) texts[0].text = "Bloom menu";
                for (int i = 1; i < texts.Length; i++) texts[i].text = "";
                t.isOn = Settings.MenuVisible.Value;
                t.onValueChanged.AddListener(v => Settings.MenuVisible.Value = v);
                copy.transform.SetAsLastSibling();
                copy.SetActive(true);
                SwarmPlugin.Log.LogInfo("Bloom menu switch added to the Gameplay settings page");
            }
            catch (Exception ex) { SwarmPlugin.Log.LogWarning("Bloom menu switch not added: " + ex.Message); }
        }
    }
}
