using System.Collections.Generic;

namespace PowerGridIsolator
{
    /// <summary>
    /// In-memory entityId -&gt; isolation-group-id lookup, scoped per planet.
    ///
    /// DSP's <c>PowerSystem</c> is a per-planet subsystem, so a group id on
    /// one planet is unrelated to the same group id on another - the outer
    /// dictionary is keyed by <c>PlanetData.id</c>.
    ///
    /// No spare field exists on <c>PowerNodeComponent</c>,
    /// <c>PowerNetworkStructures.Node</c>, or <c>PowerNetwork</c> to
    /// piggyback a group id on without breaking the vanilla save format's
    /// Export/Import layout (confirmed via decompile), so this mod keeps
    /// its own external tracking here rather than touching the game's
    /// save data. Group 0 (the default for any entity never tagged) means
    /// "ungrouped / vanilla" and is never actually stored - only non-zero
    /// tags take up space in the map.
    ///
    /// Persistence (surviving a save/reload) is handled by
    /// <see cref="SaveIO"/>, which calls <see cref="Clear"/> +
    /// <see cref="SetGroup"/> on load and <see cref="ExportAll"/> on save.
    /// This class itself stays pure in-memory state - it has no idea a
    /// save file exists.
    /// </summary>
    internal static class GroupStore
    {
        private static readonly Dictionary<int, Dictionary<int, int>> groupsByPlanet =
            new Dictionary<int, Dictionary<int, int>>();

        /// <summary>Returns the tagged group for this entity, or 0 (ungrouped) if never tagged.</summary>
        public static int GetGroup(int planetId, int entityId)
        {
            Dictionary<int, int> byEntity;
            if (!groupsByPlanet.TryGetValue(planetId, out byEntity)) return 0;

            int group;
            return byEntity.TryGetValue(entityId, out group) ? group : 0;
        }

        /// <summary>Tags an entity into a group. Passing 0 clears the tag back to "ungrouped".</summary>
        public static void SetGroup(int planetId, int entityId, int groupId)
        {
            Dictionary<int, int> byEntity;
            if (!groupsByPlanet.TryGetValue(planetId, out byEntity))
            {
                if (groupId == 0) return; // nothing to clear, avoid allocating an empty map
                byEntity = new Dictionary<int, int>();
                groupsByPlanet[planetId] = byEntity;
            }

            if (groupId == 0) byEntity.Remove(entityId);
            else byEntity[entityId] = groupId;
        }

        /// <summary>Drops every tag on every planet. Called once per session (new game or load game) before <see cref="SaveIO"/> repopulates from the current save's sidecar file.</summary>
        public static void Clear()
        {
            groupsByPlanet.Clear();
        }

        /// <summary>Every (planetId, entityId, groupId) triple currently tagged, for <see cref="SaveIO"/> to write out. Group 0 entries are never stored, so nothing here is ever "ungrouped".</summary>
        public static IEnumerable<(int planetId, int entityId, int groupId)> ExportAll()
        {
            foreach (var planetEntry in groupsByPlanet)
            {
                foreach (var entityEntry in planetEntry.Value)
                {
                    yield return (planetEntry.Key, entityEntry.Key, entityEntry.Value);
                }
            }
        }
    }
}
