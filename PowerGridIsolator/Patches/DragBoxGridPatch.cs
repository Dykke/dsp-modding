using HarmonyLib;
using UnityEngine;

namespace PowerGridIsolator
{
    /// <summary>
    /// Retints DSP's own always-running <c>UIBuildingGrid</c> (the same
    /// mesh/shader vanilla uses for build placement, dismantle, plant
    /// removal, blueprint copy/paste) to render <see cref="TagTool.DragGratBox"/>
    /// as a real terrain-conforming grid highlight, instead of drawing a
    /// screen-space overlay of our own. Reads the box directly from
    /// <see cref="TagTool"/> rather than recomputing it - the same box
    /// <see cref="TagTool.ScanPolesInGratBox"/> uses to decide which poles
    /// get tagged, so the highlight and the actual selection can never
    /// diverge.
    ///
    /// <c>material</c> and <c>displayScale</c> are private fields on
    /// <c>UIBuildingGrid</c> - reached via <c>AccessTools.FieldRefAccess</c>
    /// rather than direct member access, since this codebase does not use
    /// a publicizer against <c>Assembly-CSharp.dll</c>.
    /// </summary>
    [HarmonyPatch(typeof(UIBuildingGrid), "Update")]
    internal static class DragBoxGridPatch
    {
        private static readonly AccessTools.FieldRef<UIBuildingGrid, Material> MaterialRef =
            AccessTools.FieldRefAccess<UIBuildingGrid, Material>("material");

        private static readonly AccessTools.FieldRef<UIBuildingGrid, float> DisplayScaleRef =
            AccessTools.FieldRefAccess<UIBuildingGrid, float>("displayScale");

        // Deliberately not blue (vanilla build/blueprint) or red (vanilla
        // dismantle) - orange, moderate saturation/brightness to match.
        private static readonly Color TintColor = new Color(1f, 0.5f, 0.05f, 1f);

        // Runs after vanilla's own Update() body (and after any other mod's
        // postfix at normal priority) so this override is the final word on
        // the grid's tint/box for the frame, not something else undoing it.
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(UIBuildingGrid __instance)
        {
            TagTool tool = TagToolInitPatch.tool;
            if (tool == null || !tool.active || !tool.DragGratBox.HasValue) return;

            PlanetData planetData = GameMain.localPlanet;
            if (planetData == null || planetData.aux == null) return;

            PlanetGrid planetGrid = null;
            if (planetData.aux.activeGridIndex < planetData.aux.customGrids.Count)
            {
                planetGrid = planetData.aux.customGrids[planetData.aux.activeGridIndex];
            }
            if (planetGrid == null) return;

            Vector4 box = tool.DragGratBox.Value;

            float targetScale = planetData.realRadius * 2f;
            float displayScale = DisplayScaleRef(__instance);
            displayScale = Mathf.Abs(displayScale - targetScale) > 10f
                ? targetScale
                : displayScale * 0.8f + targetScale * 0.2f;
            DisplayScaleRef(__instance) = displayScale;

            __instance.gridRnd.enabled = true;
            __instance.gridRnd.transform.localScale = new Vector3(displayScale, displayScale, displayScale);
            __instance.gridRnd.transform.rotation = planetGrid.rotation;

            Material material = MaterialRef(__instance);
            material.SetFloat("_Segment", planetGrid.segment);
            material.SetColor("_TintColor", TintColor);
            material.SetFloat("_ReformMode", 0f);
            material.SetFloat("_ZMin", -0.5f);
            material.SetVector("_CursorGratBox", box);
        }
    }
}
