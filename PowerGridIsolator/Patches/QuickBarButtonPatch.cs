using System;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace PowerGridIsolator
{
    /// <summary>
    /// Clones DSP's own "infinite energy" toggle button (mecha energy
    /// bar) into a second, independent button that opens/closes tag mode
    /// on click - a discoverable alternative to memorizing the hotkey,
    /// same idea as RateMonitor's own <c>QuickBarButton.cs</c> (this
    /// mod's `enable quick bar button` UX reference), whose exact
    /// clone-and-reposition technique this mirrors.
    ///
    /// `GameMain.Start()` is `private`, so it can't be named via
    /// `nameof()` from another class (`CS0122`) - patched by string
    /// instead, same reason this mod's own diagnostic dump uses
    /// `AccessTools.Method(type, "Name")` for anything not guaranteed
    /// public.
    /// </summary>
    [HarmonyPatch(typeof(GameMain), "Start")]
    internal static class QuickBarButtonPatch
    {
        private static UIButton button;

        [HarmonyPostfix]
        private static void Postfix()
        {
            if (button != null) return;

            try
            {
                UIButton infiniteEnergyButton = UIRoot.instance.uiGame.energyBar.infiniteEnergyButton;
                if (infiniteEnergyButton == null) return;

                GameObject clone = UnityEngine.Object.Instantiate(
                    infiniteEnergyButton.gameObject, infiniteEnergyButton.transform.parent.parent);
                clone.name = "[PowerGridIsolator] Toggle";

                RectTransform reference = (RectTransform)UIRoot.instance.uiGame.energyBar.energyChangesTip.transform;
                clone.transform.localPosition = new Vector3(
                    reference.localPosition.x - reference.rect.width / 1.5f - 50f,
                    clone.transform.localPosition.y,
                    clone.transform.localPosition.z);
                clone.SetActive(true);

                Sprite icon = FindPowerNodeIcon();
                if (icon != null)
                {
                    Transform iconTransform = clone.transform.Find("icon");
                    if (iconTransform != null)
                    {
                        Image image = iconTransform.GetComponent<Image>();
                        if (image != null) image.sprite = icon;
                    }
                }

                button = clone.GetComponent<UIButton>();
                button.onClick += OnClick;
                button.tips.corner = 8;
                button.tips.tipTitle = "PowerGridIsolator";
                button.tips.tipText = "Toggle pole-tagging mode (" + FormatShortcut(Plugin.Config.ToggleTagModeKey.Value) + ")";

                PowerGridIsolatorLog.Info("[ui] Quick-bar toggle button created.");
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Warn("[ui] Failed to create quick-bar button: " + ex);
            }
        }

        private static void OnClick(int _)
        {
            if (!Plugin.Config.EnableIsolation.Value) return;
            TagToolActivatePatch.RequestToggle();
        }

        /// <summary>"LeftControl + G", not KeyboardShortcut.ToString()'s own "G + LeftControl" - the modifier-first order matches how a shortcut is conventionally read/written (e.g. "Ctrl+C").</summary>
        private static string FormatShortcut(KeyboardShortcut shortcut)
        {
            var sb = new StringBuilder();
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                sb.Append(modifier).Append(" + ");
            }
            sb.Append(shortcut.MainKey);
            return sb.ToString();
        }

        /// <summary>Finds any item whose prefab is a power pole/tower and returns its icon - avoids hardcoding a specific item id (e.g. Tesla Tower) that hasn't been verified against this decompile.</summary>
        private static Sprite FindPowerNodeIcon()
        {
            ItemProto[] items = LDB.items.dataArray;
            for (int i = 0; i < items.Length; i++)
            {
                ItemProto item = items[i];
                if (item != null && item.prefabDesc != null && item.prefabDesc.isPowerNode)
                {
                    return item.iconSprite;
                }
            }
            return null;
        }
    }
}
