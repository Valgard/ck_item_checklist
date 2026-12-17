using System.Collections.Generic;
using UnityEngine;

namespace ItemChecklist.Possession
{
    /// <summary>The skins a pet can have, each with the int key this mod files it under.
    /// <para>Since CK 1.3.1 a skin is a data block address (<c>PetSkinCD.currentSkin</c>), no longer an index, and a pet's
    /// pool is <c>PetSkinPoolBuffer</c>, which mods may extend. The catalogue's <c>Variation</c> slot and the
    /// <c>petskins-*.txt</c> store still need an int that means the same skin in every session, so:</para>
    /// <list type="bullet">
    /// <item>a vanilla skin keeps the index it had before 1.3.1. The game ships that mapping for its own save upgrade and
    /// declares it frozen (<c>PetSkinIndexToDataBlockMapping</c>), so collections saved by earlier versions stay valid
    /// without a migration;</item>
    /// <item>any other skin gets a negative key hashed from its address. Its position in the pool would shift whenever a mod
    /// that adds skins comes or goes, and the collected tick would move to another skin.</item>
    /// </list></summary>
    internal static class PetSkins
    {
        public readonly struct Skin
        {
            public readonly int Key;
            public readonly DataBlockAddress Address;

            public Skin(int key, DataBlockAddress address)
            {
                Key = key;
                Address = address;
            }
        }

        private static readonly List<Skin> None = new List<Skin>();
        private static readonly Dictionary<int, List<Skin>> s_byPet = new Dictionary<int, List<Skin>>();
        private static PetSkinIndexToDataBlockMapping s_vanilla;
        private static bool s_vanillaResolved;

        /// <summary>The pet's obtainable skins, vanilla ones first in their old order. Empty while the object database is
        /// not ready, and for a pet without a skin pool.</summary>
        public static List<Skin> Of(ObjectID pet)
        {
            if (s_byPet.TryGetValue((int)pet, out var known))
                return known;
            if (!PugDatabase.HasComponent<PetCD>(pet))
                return None; // not cached: the database may simply not be ready yet

            var skins = new List<Skin>();
            var pool = PugDatabase.GetBuffer<PetSkinPoolBuffer>(pet);
            if (pool.IsCreated)
            {
                for (int i = 0; i < pool.Length; i++)
                    skins.Add(new Skin(KeyFor(pet, pool[i].skinID), pool[i].skinID));
            }
            // Vanilla keys are 0..n, all others negative.
            skins.Sort((a, b) => (a.Key < 0) != (b.Key < 0) ? (a.Key < 0 ? 1 : -1) : a.Key.CompareTo(b.Key));
            s_byPet[(int)pet] = skins;
            return skins;
        }

        /// <summary>The key of the skin a pet wears, or false when that skin is none of the pet's own (its mod is gone).
        /// <para>The game draws the pool's first skin then. Counting that one would tick it in the ever-owned collection,
        /// which nothing can undo, for a skin the player may never have had.</para></summary>
        public static bool TryKeyOf(ObjectID pet, PetSkinCD skin, out int key)
        {
            var skins = Of(pet);
            key = 0;
            if (skins.Count == 0)
                return true; // a pet without a skin pool has the one row under key 0
            foreach (var s in skins)
            {
                if (s.Address != skin.currentSkin)
                    continue;
                key = s.Key;
                return true;
            }
            return false;
        }

        /// <summary>The gradient that recolours the pet's icon for this skin.</summary>
        public static bool TryGetGradient(ObjectID pet, int key, out GradientMapDataBlock gradient)
        {
            foreach (var s in Of(pet))
                if (s.Key == key)
                    return new DataBlockRef<GradientMapDataBlock>(s.Address).TryGet(out gradient);
            gradient = null;
            return false;
        }

        private static int KeyFor(ObjectID pet, DataBlockAddress address)
        {
            var mapping = Vanilla();
            if (mapping != null)
            {
                foreach (var list in mapping.pets)
                {
                    if (list.petObjectID != pet)
                        continue;
                    for (int i = 0; i < list.skins.Count; i++)
                        if (list.skins[i].address == address)
                            return i;
                }
            }
            long mixed = address.lowBits ^ (address.highBits * 31);
            return (int)(mixed ^ (mixed >> 32)) | int.MinValue;
        }

        private static PetSkinIndexToDataBlockMapping Vanilla()
        {
            if (!s_vanillaResolved)
            {
                s_vanillaResolved = true;
                s_vanilla = Resources.Load<PetSkinIndexToDataBlockMapping>("PetSkinIndexToDataBlockMapping");
                if (s_vanilla == null)
                    Debug.LogError(
                        "[ItemChecklist] The game's pet skin mapping is missing; skins collected before Core Keeper 1.3.1 will show as not collected"
                    );
            }
            return s_vanilla;
        }
    }
}
