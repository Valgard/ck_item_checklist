using System.Collections.Generic;
using HarmonyLib;

namespace ItemChecklist
{
    /// <summary>
    /// Harmony postfix on <c>CharacterData.OnAfterDeserialize</c>.
    ///
    /// <para>Timing reality (verified live 2026-05-24): CK fires this for
    /// ALL character slots on boot / char-select / world-load. EVERY fire
    /// happens BEFORE <c>Manager.main.player</c> is spawned. We cannot
    /// filter live; we cache and resolve later.</para>
    ///
    /// <para>Cache key: <c>characterGuid</c> from <c>CharacterData</c>.
    /// The active-character resolution happens in
    /// <see cref="ItemChecklistMod.Update"/> via the
    /// <c>SaveManagerActiveSelectHook.ActiveGuid</c>, which this postfix
    /// sets on the first deserialize after <c>SetCharacterId</c>. That
    /// deserialize is the hosting process's server-world decode of the
    /// joining player's data, not a file read — so the pairing holds only
    /// when this process hosts its own world (see
    /// <see cref="SaveManagerActiveSelectHook"/>; remote/dedicated join is
    /// unverified in play).</para>
    ///
    /// <para><b>History:</b> the original Iter-3.6 cache keyed on
    /// <c>playerName</c> from <c>CharacterCustomization</c> — vulnerable
    /// to same-name collisions on multi-char saves ("last deserialized
    /// 'Hans' wins"). Subsequent migration to <c>characterGuid</c>
    /// removes the collision risk. Of the alternatives tried before that,
    /// two do not work: <c>PlayerController.characterGuid</c> does not
    /// exist, and <c>HarmonyLib.Traverse</c> on the private
    /// <c>characterData[]</c> field is on the sandbox's type deny list. Two
    /// more were written off as sandbox-banned on 2026-05-24 and are not:
    /// <c>Manager.saves.GetCharacterGuid()</c> passes verification (the
    /// sandboxed ItemBrowser calls it), and
    /// <c>EntityManager.HasComponent&lt;CharacterGuidCD&gt;</c> plus
    /// <c>GetComponentData</c> passed isolated probes on 2026-09-03 — the
    /// illegal references counted in May were misattributed to it (see the
    /// parent handbook, docs/ck/harmony-and-ecs.md). What this class does
    /// instead is read <c>__instance.characterGuid</c> directly off the
    /// patched instance — a plain field access.</para>
    /// </summary>
    [HarmonyPatch(typeof(CharacterData), nameof(CharacterData.OnAfterDeserialize))]
    internal static class CharacterDataDiscoverySnapshot
    {
        /// <summary>characterGuid → packed (objectId, variation) keys,
        /// populated as CK deserializes each character slot. Read by
        /// <see cref="ItemChecklistMod.Update"/> once the active player
        /// spawns and <c>SaveManagerActiveSelectHook.ActiveGuid</c>
        /// is set.</summary>
        internal static readonly Dictionary<string, long[]> Cache = new Dictionary<string, long[]>();

        [HarmonyPostfix]
        static void After(CharacterData __instance)
        {
            if (__instance == null || __instance.discoveredObjects2 == null)
                return;

            string guid = __instance.characterGuid;
            if (string.IsNullOrEmpty(guid))
                return;

            int count = __instance.discoveredObjects2.Count;
            long[] packedKeys;
            if (count == 0)
            {
                packedKeys = System.Array.Empty<long>();
            }
            else
            {
                packedKeys = new long[count];
                for (int i = 0; i < count; i++)
                {
                    var record = __instance.discoveredObjects2[i];
                    packedKeys[i] = DiscoveredState.PackKey((int)record.objectID, record.variation);
                }
            }

            // Cache by guid for later lookup.
            Cache[guid] = packedKeys;

            // Active-char detection: the first deserialize after SetCharacterId(id)
            // is taken as the active char. SetCharacterId itself deserializes
            // nothing; what follows it is the server world's decode of the
            // joining player's data (StartGameRPCSystem → GetCharacterDataFromSerialized),
            // which runs in THIS process only when it hosts the world. On a
            // remote/dedicated join nothing here consumes the flag (derived from
            // the 1.3.0.5 decompile, UNVERIFIED IN PLAY).
            if (SaveManagerActiveSelectHook.AwaitingActiveDeserialize)
            {
                SaveManagerActiveSelectHook.ActiveGuid = guid;
                SaveManagerActiveSelectHook.AwaitingActiveDeserialize = false;
            }
        }
    }
}
