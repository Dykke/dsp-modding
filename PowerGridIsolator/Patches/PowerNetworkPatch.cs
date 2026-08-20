using System;
using System.Collections.Generic;
using HarmonyLib;
using PowerNetworkStructures;

namespace PowerGridIsolator
{
    /// <summary>
    /// PowerSystem.OnNodeAdded - the merge-time isolation filter.
    ///
    /// DSP's power grid merges purely by physical range: whenever a pole
    /// is built, OnNodeAdded scans every existing PowerNetwork's node list
    /// for anything within connect distance and merges across on a hit.
    /// There is no way in vanilla to keep two in-range poles from joining
    /// the same network.
    ///
    /// Approach: rather than reimplementing OnNodeAdded's ~160-line body
    /// (it also does unrelated "claim nearby unassigned consumers" work
    /// this mod must not disturb), a Prefix temporarily hides every
    /// PowerNetwork whose poles belong to a different isolation group
    /// than the node being added, by swapping PowerNetwork.nodes to a
    /// shared empty list for the duration of the call. The original
    /// method's range scan (the only place it reads .nodes) then simply
    /// never finds those poles as connection candidates, so no cross-group
    /// merge can happen - everything else the method does (consumer
    /// claiming, network bookkeeping) runs completely unmodified.
    ///
    /// A HarmonyFinalizer - not a Postfix - restores the hidden lists, so
    /// the swap is undone even if OnNodeAdded (or this Prefix) throws.
    /// This mirrors this workspace's usual "snapshot in Prefix, restore
    /// unconditionally afterward" pattern, but restore-via-finalizer
    /// instead of restore-via-postfix because here the "damage" (an
    /// emptied node list) needs undoing even on the exception path - a
    /// plain Postfix would silently skip if the original threw.
    ///
    /// Group 0 (never tagged) is not a wildcard - it behaves as its own
    /// group, so two untagged poles still merge with each other exactly
    /// like vanilla, but a tagged pole never merges with an untagged one
    /// either. With nothing tagged (GroupStore empty), every pole is
    /// group 0, so this patch is a complete no-op.
    /// </summary>
    [HarmonyPatch(typeof(PowerSystem), nameof(PowerSystem.OnNodeAdded))]
    internal static class PowerNetworkPatch
    {
        // Shared sentinel. Only ever read by the original method during the
        // hidden window (nothing is added to a hidden network's node list
        // mid-call - see the class doc), so sharing one instance across
        // every simultaneously-hidden network in a single call is safe.
        private static readonly List<Node> EmptyNodes = new List<Node>();

        internal sealed class HiddenNetwork
        {
            public PowerNetwork Net;
            public List<Node> Nodes;
        }

        [HarmonyPrefix]
        private static void Prefix(PowerSystem __instance, int nodeId, out List<HiddenNetwork> __state)
        {
            __state = null;
            try
            {
                if (!Plugin.Config.EnableIsolation.Value) return;
                if (__instance == null || __instance.nodePool == null) return;
                if (nodeId <= 0 || nodeId >= __instance.nodePool.Length) return;

                int planetId = __instance.planet != null ? __instance.planet.id : 0;
                int entityId = __instance.nodePool[nodeId].entityId;
                int myGroup = GroupStore.GetGroup(planetId, entityId);

                var hidden = new List<HiddenNetwork>();
                // Assigned to __state up front (not just at the end) so that
                // if something below throws partway through the loop, the
                // Finalizer still sees exactly what was hidden so far - not
                // null, and not a list that was never wired up.
                __state = hidden;

                var netPool = __instance.netPool;
                var nodePool = __instance.nodePool;
                for (int i = 1; i < __instance.netCursor; i++)
                {
                    PowerNetwork net = netPool[i];
                    if (net == null || net.id == 0 || net.nodes == null || net.nodes.Count == 0) continue;

                    // Every existing network is single-group internally by
                    // construction (this same filter runs on every prior
                    // OnNodeAdded call), so one representative node's group
                    // stands in for the whole network - no need to check
                    // every member.
                    int repNodeId = net.nodes[0].id;
                    if (repNodeId <= 0 || repNodeId >= nodePool.Length) continue;
                    int repGroup = GroupStore.GetGroup(planetId, nodePool[repNodeId].entityId);
                    if (repGroup == myGroup) continue;

                    hidden.Add(new HiddenNetwork { Net = net, Nodes = net.nodes });
                    net.nodes = EmptyNodes;
                }

                if (hidden.Count > 0 && PowerGridIsolatorLog.IsDebugEnabled())
                {
                    PowerGridIsolatorLog.Info("[merge] entityId=" + entityId + " group=" + myGroup
                        + " hid " + hidden.Count + " out-of-group network(s) for this connection pass");
                }
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Error("OnNodeAdded group-filter prefix threw: " + ex);
            }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, List<HiddenNetwork> __state)
        {
            if (__state != null)
            {
                for (int i = 0; i < __state.Count; i++)
                {
                    __state[i].Net.nodes = __state[i].Nodes;
                }
            }

            // Never swallow or replace a real exception - just guarantee the
            // restore above always runs. Returning the same exception
            // re-throws it unchanged; returning null when __exception is
            // already null is a no-op.
            return __exception;
        }
    }
}
