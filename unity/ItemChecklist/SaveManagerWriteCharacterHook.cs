using HarmonyLib;

namespace ItemChecklist
{
    /// <summary>
    /// Harmony postfix on <c>SaveManager.WriteCharacter(int)</c> — the point where CK
    /// hands the character file over to be written
    /// (<c>characterFiles[saveId].Write(EncodeJson(...))</c>), which fires on autosave
    /// AND "Save &amp; Quit". Persists the possession ledger on the same triggers as
    /// CK's own character save — not at the same moment: CK only queues its file for a
    /// background write thread, while this postfix writes synchronously, so the ledger
    /// normally lands first. The postfix also runs when CK wrote nothing (a dead
    /// active character, a character file from a newer version). Details:
    /// <c>docs/ck/persistence.md</c> in the parent repository.
    ///
    /// <para>This is the symmetric counterpart to the
    /// <see cref="CharacterDataDiscoverySnapshot"/> / <c>OnAfterDeserialize</c> load
    /// path, and the primary persistence trigger for Iter-20.</para>
    ///
    /// <para>Why this hook exists: the original GUID-clear save only fired when CK
    /// called <c>SaveManager.SetCharacterId(-1)</c>, and nothing in the game ever
    /// calls it with <c>-1</c> (checked in 1.2.1.5 and 1.3.1.3): returning to the menu
    /// resets the field directly in <c>SaveManager.OnSceneUnload</c>. So the ledger
    /// never reached disk on a clean quit (the file simply stayed absent, with no save
    /// error). Hooking the real write closes
    /// that gap and aligns our cadence with CK's. The no-arg <c>WriteCharacter()</c>
    /// delegates to this <c>int</c> overload, so patching it covers both call paths.</para>
    /// </summary>
    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.WriteCharacter), new[] { typeof(int) })]
    internal static class SaveManagerWriteCharacterHook
    {
        [HarmonyPostfix]
        static void After() => ItemChecklistMod.SavePossessionLedger();
    }
}
