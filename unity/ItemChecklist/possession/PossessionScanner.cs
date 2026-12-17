using System.Collections.Generic;
using Pug.Automation; // MineableCD
using Unity.Collections;
using Unity.Entities;
using Unity.Transforms;
using UnityEngine;

namespace ItemChecklist.Possession
{
    /// <summary>
    /// Reads the live ECS world each refresh: classifies inventory entities, writes
    /// the contents of currently-loaded counted containers into the per-(x,z) ledger,
    /// and returns the merged possession view (carried + live-or-remembered storage).
    /// </summary>
    internal static class PossessionScanner
    {
        // Pick the world holding the inventories (ServerWorld in SP) by max count of
        // ContainedObjectsBuffer entities — never hardcode the name.
        private static World ResolveWorld()
        {
            World best = null;
            // Iter-43: start at 0, not -1. At -1 a world with ZERO ContainedObjectsBuffer entities
            // still won the max-count pick, so a wrong-world selection was possible and equally
            // silent. There is no legitimate case for picking an empty one: the player entity
            // itself carries a ContainedObjectsBuffer, so the real world always has >= 1 once a
            // character exists. No candidate now means "no world yet" — reported by the caller.
            int bestCount = 0;
            foreach (var w in World.All)
            {
                if (w == null || !w.IsCreated)
                    continue;
                using var q = w.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ContainedObjectsBuffer>());
                int n = q.CalculateEntityCount();
                if (n > bestCount)
                {
                    bestCount = n;
                    best = w;
                }
            }
            return best;
        }

        /// <summary>Update the ledger from the live world and return the merged view.
        /// `allowPrune` MUST be false until the world has been stably loaded for a
        /// grace period: right after a world load/teleport the chunks stream in
        /// asynchronously, so a container near the player may be absent from the query
        /// for a few seconds — pruning then would wrongly delete real (just-not-yet-
        /// streamed) storage and overwrite the persisted file with the loss.</summary>
        public static PossessionView Scan(PossessionLedger ledger, PetCollection pets, float radius, bool allowPrune)
        {
            bool diag = ModConfig.Diagnostics;
            // Iter-44: read the clock unconditionally. It was diag-gated, but the anomaly
            // suppression below needs to know how long ago the previous scan ran — with the field
            // only written under diagnostics, a default-off session had no cadence signal at all.
            // One Time call per scan interval is free.
            float nowRt = Time.realtimeSinceStartup;
            float dT0 = diag ? nowRt : 0f;

            // Iter-44: at most ONE scan per frame. `ItemChecklistMod.Update` has two call sites with
            // no return between them — the interval timer and the hotkey open — so pressing the
            // toggle on the frame the timer fires ran two scans against an IDENTICAL ECS world;
            // nothing steps the simulation inside our Update. That used to be merely wasted work,
            // but the ledger's "one miss is not evidence" rule counts scans, so the same read twice
            // looked like two independent observations and voided the delay entirely — on the
            // routine action of opening the checklist at base. Returning the cached view is also
            // exactly as fresh as re-reading would be.
            if (_lastScanFrame == Time.frameCount && _lastView != null)
                return _lastView;

            var world = ResolveWorld();
            if (world == null)
            {
                // Iter-43: was a bare early-return that logged NOTHING, ever, even under
                // diagnostics — every row then shows an em-dash and the Possession counter reads
                // 0 / M with no explanation anywhere. Display-only (with no world there is no
                // scan, and the prune is skipped via havePlayer), so one warning per session is
                // the right weight — not a durable incident.
                // Iter-44: gated on IsInPlayableWorld and RE-ARMED on every successful resolve.
                // As a bare per-process one-shot it was spent by the benign case — Iter-43's own
                // in-game notes record it firing during a world load, i.e. exactly where the
                // message says it is harmless — so a genuine mid-play world loss, the case worth
                // hearing about, would then have been silent for the rest of the session.
                if (!_worldNullWarned && WorldState.IsInPlayableWorld)
                {
                    _worldNullWarned = true;
                    Debug.LogWarning(
                        "[ItemChecklist] possession scan skipped while in a playable world: no ECS world resolved. "
                            + "Owned counts will read 0 until a world is available."
                    );
                }
                return PossessionView.Empty;
            }
            _worldNullWarned = false; // a resolve worked → re-arm, so the next real loss is heard
            var em = world.EntityManager;
            float dTWorld = diag ? Time.realtimeSinceStartup : 0f;

            // COUNT PATHS — the canonical numbering, used by every comment here and in
            // docs/architecture.md § possession. Do not renumber:
            //   #1 = carried        (the player's own ContainedObjectsBuffer; never persisted)
            //   #2 = container contents (AddBuffer — legitimate stored possession)
            //   #3 = the placed object itself (AddOne — gated by IsWorldNature)
            // #2 and #3 both write the SAME per-tile dict in the ledger, which records no
            // provenance — that missing distinction is what Iter-42 below is about.

            // Iter-42: the Iter-28 one-time world-nature eviction used to run here, gated on a
            // `WorldNaturePruned` ledger flag. It was REMOVED because it destroyed real possession:
            // the flag lived only in memory (Serialize never wrote it), so a ledger freshly read
            // from disk always started `false` and the "one-time" sweep ran on EVERY world load —
            // and `PruneByPredicate` cannot tell path #3 (the placed object, which SHOULD be
            // evicted) from path #2 (the same id STORED in a chest, legitimate possession), since
            // both land in the same per-tile dict. So every load wiped stored nature (measured on a
            // real save: 21 ids / 2677 units, incl. 1129 stored Stalagmite + 598 Mushroom). At base
            // the live scan wrote it straight back — invisible; loading FAR from base left it gone
            // until the player returned, and the next autosave persisted the loss.
            // Removing it is safe, not merely a lesser evil: the Iter-28 write gate below keeps
            // path-#3 nature out of the ledger at the source (with one narrow exception — the
            // locked-chest / boss-statue branch AddOnes before `info` is fetched, so it never
            // consults IsWorldNature; those ids are deliberately owned furniture), and the
            // Iter-31/41 v2→v3 discard migrations dropped every pre-gate ledger, so no v3 ledger
            // can hold a path-#3 nature backlog.
            // If an id is ever ADDED to the blacklist, existing ledgers keep their path-#3 entries
            // for it (an over-count — the safe direction, never a loss) until one of two
            // mechanisms clears them, both of which now need the SAME premise. Iter-43's I4 ended
            // the unconditional dict replacement that used to make this self-heal automatic, and
            // Iter-44 defines exactly what replaced it:
            //   • on a tile that is re-observed, `PossessionLedger.Publish` drops the no-longer-
            //     written id only when that tile's contents may shrink — the world is past the
            //     streaming grace (`allowPrune`) AND either a container was observed there OR the
            //     scan would have seen anything standing there (player within PruneRadius AND
            //     anchor-covered). A tile observed from far away (only its co-located torch in
            //     range at ~95 tiles) deliberately keeps the id: that is the I4 protection.
            //   • on a tile that held nothing else, `PruneStaleNear` drops the whole tile under
            //     the same grace + player-near + anchor-covered premise.
            // So a blacklist addition self-heals on the next visit to that tile, not merely on any
            // scan that sees it — and note both paths need the tile to stay anchor-covered, so if
            // its workbench is gone (or AnchorRadius was lowered past it) the entry simply
            // persists. Neither path deletes by id-predicate.

            // Anchors = WORKBENCHES + the crafting stations standing within a workbench's
            // radius. Iter-31: a base is SEEDED by a workbench — the first thing a player
            // builds and what a real base is built around; CK places none in world structures.
            // Around it, the base's other stations (seed extractors, campfires, furnaces) also
            // anchor — but ONLY when near a workbench, so the SAME campfire in a workbench-less
            // abandoned camp does NOT anchor, and the camp's loot chest + surrounding nature/
            // boulders stop counting as owned. Replaces the old "any CraftingCD + ≥2-cluster"
            // heuristic, which mistook world structures (campfire + seed extractor) for bases.
            // Validated against a real save: 11 workbenches all at base, 0 in any remote cluster.
            var stations = new List<Vector2>();
            var workbenches = new List<Vector2>();
            using (
                var anchorQuery = em.CreateEntityQuery(
                    ComponentType.ReadOnly<CraftingCD>(),
                    ComponentType.ReadOnly<LocalTransform>(),
                    ComponentType.ReadOnly<ObjectDataCD>()
                )
            )
            using (var anchorEnts = anchorQuery.ToEntityArray(Allocator.TempJob))
            {
                for (int i = 0; i < anchorEnts.Length; i++)
                {
                    var od = em.GetComponentData<ObjectDataCD>(anchorEnts[i]);
                    if (od.objectID == ObjectID.Player)
                        continue;
                    var p = em.GetComponentData<LocalTransform>(anchorEnts[i]).Position;
                    var v = new Vector2(p.x, p.z);
                    stations.Add(v);
                    if (PossessionClassifier.IsWorkbench((int)od.objectID))
                        workbenches.Add(v);
                }
            }

            // A station anchors the base iff it stands within AnchorRadius of a workbench (a
            // workbench is trivially within 0 of itself, so it always anchors). The link is to
            // WORKBENCHES only — never station→station — so the base cannot chain out to a far
            // structure. No workbench loaded → no base here → nothing counted.
            float wr2 = radius * radius;
            var anchors = new List<Vector2>();
            if (workbenches.Count > 0)
                foreach (var s in stations)
                    if (WithinAnchor(workbenches, s.x, s.y, wr2))
                        anchors.Add(s);
            // One tile for every cattle colour this scan — computed once, not per animal. See
            // CattleAuxTile for why it is deliberately independent of where the animals stand.
            long cattleAuxTile = CattleAuxTile(anchors, 0L);
            bool haveCattleAuxTile = anchors.Count > 0;
            float dTAnchors = diag ? Time.realtimeSinceStartup : 0f;

            // ALL placed entities (not just containers) so the placed object itself
            // counts — a workbench/torch/decoration is owned even with no inventory.
            using var objQuery = em.CreateEntityQuery(ComponentType.ReadOnly<ObjectDataCD>(), ComponentType.ReadOnly<LocalTransform>());
            using var ents = objQuery.ToEntityArray(Allocator.TempJob);
            // Bulk-copy the two components read for EVERY entity (chunk-sequential memcpy)
            // instead of a per-entity GetComponentData random chunk lookup in the loop.
            // The three arrays are index-aligned: same query, captured back-to-back with no
            // structural change between, so ents[i]/ods[i]/xforms[i] are the same entity.
            // Per-entity `em` access then remains only for the player + gate-passers
            // (HasComponent/GetBuffer/PetOwner), i.e. the gated minority — not all N.
            using var ods = objQuery.ToComponentDataArray<ObjectDataCD>(Allocator.TempJob);
            using var xforms = objQuery.ToComponentDataArray<LocalTransform>(Allocator.TempJob);

            var carried = new Dictionary<int, int>();
            var carriedAux = new Dictionary<long, int>(); // Iter-41: live carried + active-pet skins/colours
            var auxScan = new Dictionary<long, Dictionary<long, int>>(); // per-tile remembered aux (pets/cattle/paint)
            var liveKeys = new HashSet<long>();
            // Iter-43: tiles where a CONTAINER entity was actually observed this scan, i.e. whose
            // stored CONTENTS this scan confirmed. Iter-44: this is the ONE fact the scanner
            // uniquely knows and the only per-tile evidence it still passes to `Publish` — it is no
            // longer read as a permission for both dimensions, because a container says nothing
            // about a tile's cattle/paint aux, which has entirely different producers.
            var containerTiles = new HashSet<long>();
            float r2 = radius * radius;
            Vector2 playerPos = default;
            bool havePlayer = false;

            // Accumulate per tile (x,z): multiple counted entities can share a tile
            // (e.g. a torch standing on a mannequin's tile). Their contents MERGE, and the tile is
            // published to the ledger ONCE at the end — an earlier entity's contribution must not
            // be overwritten by the next entity on the same tile (Iter-20: publishing per entity
            // lost the mannequin's displayed armor → counted 0).
            var scan = new Dictionary<long, Dictionary<int, int>>();
            // Iter-45: path #3 (the placed object itself) accumulates separately from path #2 (a
            // container's contents). Same per-tile merge discipline, different provenance — see
            // PossessionLedger.TileEntry.
            var placedScan = new Dictionary<long, Dictionary<int, int>>();
            int dNear = 0;

            for (int i = 0; i < ents.Length; i++)
            {
                var e = ents[i];
                var od = ods[i]; // bulk array, not GetComponentData(e)
                int id = (int)od.objectID;
                var pos = xforms[i].Position; // bulk array, not GetComponentData(e)

                if (od.objectID == ObjectID.Player)
                {
                    if (em.HasComponent<ContainedObjectsBuffer>(e))
                        AddBuffer(em, e, carried, carriedAux);
                    // The active/summoned pet is a live entity beside its item, which stays in the
                    // pet slot of the player's ContainedObjectsBuffer (HandlePetSpawnAndDespawnJob removes a pet
                    // whose slot no longer holds it). AddBuffer has counted that item, so the entity
                    // counts only when the slot does not show it — counting both made one pet two.
                    if (em.HasComponent<PetOwnerCD>(e))
                    {
                        var owner = em.GetComponentData<PetOwnerCD>(e);
                        if (
                            owner.PetEntity != Entity.Null
                            && em.Exists(owner.PetEntity)
                            && em.HasComponent<PetCD>(owner.PetEntity)
                            && em.HasComponent<ObjectDataCD>(owner.PetEntity)
                            && !IsInPetSlot(em, e, owner)
                        )
                        {
                            var pod = em.GetComponentData<ObjectDataCD>(owner.PetEntity);
                            var pcd = em.GetComponentData<PetCD>(owner.PetEntity);
                            int skin = PetSkins.KeyOf(
                                pod.objectID,
                                InventoryHandler.TryGetExtraInventoryData<PetSkinCD>(pcd.inventoryAuxDataIndex, out var sd),
                                sd
                            );
                            long pk = DiscoveredState.PackKey((int)pod.objectID, skin);
                            carriedAux[pk] = (carriedAux.TryGetValue(pk, out var pc) ? pc : 0) + 1;
                        }
                    }
                    playerPos = new Vector2(pos.x, pos.z);
                    havePlayer = true;
                    continue;
                }

                // Cheap range gate first → DB/type checks only for near-anchor entities.
                if (!WithinAnchor(anchors, pos.x, pos.z, r2))
                    continue;
                if (diag)
                    dNear++;

                long key = PossessionLedger.Key(Mathf.RoundToInt(pos.x), Mathf.RoundToInt(pos.z));

                // Iter-16.3/17: a live cattle animal is a Creature ECS entity (not
                // PlaceablePrefab), so it fails the furniture gate below. Near a workbench anchor
                // it is "in my pen" → count it, credited per (ADULT species, colour variation) so
                // each of the species' 5 colour slots shows its own owned count (a baby calf ticks
                // the adult at its colour). Wild animals roam far from any anchor → excluded by
                // WithinAnchor above. Spoiler-gated on per-colour discovery (OwnedCount).
                // Iter-41: a penned cow WANDERS, so keying its colour aux by its transient tile
                // accumulated a stale entry per visited tile (a per-colour over-count in the
                // 48..~91 ring, where old tiles are neither pruned nor reconciled). Its answer was
                // the anchor NEAREST TO THE ANIMAL, believed stable because anchors do not move —
                // but the animal does, so the nearest one changes and the key hopped anyway.
                // Iter-44 keys it to ONE anchor tile per scan, independent of the animals; the
                // measurement that forced that and the two costs it removes are in CattleAuxTile.
                // Iter-44: a stable tile is what makes the aux shrink rule work, and the old
                // "SetLiveAux replaces, no accumulation" wording no longer describes it. The
                // publish MERGES, and this tile's aux may shrink only past the streaming grace AND
                // when the scan would have seen anything here (player within PruneRadius AND
                // anchor-covered) — "some aux was observed on this tile" is deliberately not
                // evidence, since one tile's aux can have several unrelated producers. So the
                // pen's last animal of a colour is now actually dropped when the player stands at
                // the empty pen — the C-1 case, where this key could never shrink at all, because
                // `containerTiles` is added to only by the container branch and a station tile
                // carries CraftingCD (it therefore lands there only by co-location with an
                // unrelated chest, i.e. never for a reason connected to this aux). While away the
                // anchor tile stays remembered (nothing may shrink), as Iter-41 requires.
                if (em.HasComponent<CattleCD>(e))
                {
                    long cckey = DiscoveredState.PackKey(CattleRegistry.AdultOf(id), od.variation);
                    var a = TileAux(auxScan, haveCattleAuxTile ? cattleAuxTile : key);
                    a[cckey] = (a.TryGetValue(cckey, out var cc) ? cc : 0) + 1;
                    continue;
                }

                // Locked chests + boss statues: count the placed OBJECT as owned, but
                // NOT its contents. A locked chest is placeable furniture the player
                // owns, yet its loot is unknown until opened; a boss statue is typed
                // NonUsable + not Mineable so it would fail the generic filter below.
                if (PossessionClassifier.IsLockedChest(id) || PossessionClassifier.IsBossStatue(id))
                {
                    AddOne(Tile(placedScan, key), id);
                    continue;
                }

                // `ObjectType.PlaceablePrefab` + near-anchor is the "placed furniture I
                // own" gate. MineableCD is NOT required — some owned placeables (a
                // training Dummy, a WayPoint) are removed via a menu, not by mining, and
                // would otherwise be missed. Type 800 already excludes DroppedItem(0),
                // NPCs(900), TheCore(0); stations fall out via !CraftingCD below.
                var info = PugDatabase.GetObjectInfo(od.objectID, od.variation);
                if (info == null || (int)info.objectType != PossessionClassifier.PlaceablePrefab)
                    continue;
                if (diag)
                    DiagRecordPlaced(id, info);

                // A placed object within range. Iter-28: count the object itself ONLY when it
                // is NOT world-spawned nature. Wild nature (bushes/grass/kelp/stalagmites/ruins)
                // is excluded here so it never enters the ledger (the autosave-serialize spike);
                // it still counts via container contents (AddBuffer below) or carried. Walls/
                // torches/furniture/trophies/waypoints are kept. Stations' transient input/
                // output slots are NOT counted (the !CraftingCD guard).
                bool owned = !PossessionClassifier.IsWorldNature(id, info);
                bool isContainer = !em.HasComponent<CraftingCD>(e) && em.HasComponent<ContainedObjectsBuffer>(e);
                if (!owned && !isContainer)
                    continue; // wild nature with no storage → skip
                // Iter-45: path #3 goes into its OWN accumulator. The two paths wrote one dict from
                // Iter-20 to Iter-44 — the missing provenance behind Iter-42 — so the reverse index
                // could not tell a chest holding a torch from a torch standing there.
                if (owned)
                    AddOne(Tile(placedScan, key), id);
                // Iter-17: a painted/coloured placeable carries its paint colour in variation →
                // also credit per (id, colour) for the per-colour slot (live-only). variation 0
                // = base item, already counted by AddOne. Tile floors/walls aren't individual
                // entities → never reach here → "—".
                if (owned && od.variation != 0)
                {
                    long cck = DiscoveredState.PackKey(id, od.variation);
                    var a = TileAux(auxScan, key);
                    a[cck] = (a.TryGetValue(cck, out var pcc) ? pcc : 0) + 1;
                }
                if (isContainer)
                {
                    containerTiles.Add(key);
                    AddBuffer(em, e, Tile(scan, key), TileAux(auxScan, key));
                }
            }

            // Iter-43: capture the pre-mutation ledger size so the DIAG line can report the
            // TRANSITION rather than just the endpoint. `TileCount` is O(1) so the tile count is
            // always available; the pair sum costs an iteration and is diag-only.
            int lcBefore = ledger.TileCount;
            int lpBefore = diag ? ledger.PairCount : 0;

            // Iter-41/44: the radius at which "not observed" may be read as "gone". Iter-41
            // grounded it in the CK code AND an in-game measurement (they disagree, and the
            // smaller one governs):
            //   • Hard load floor (decompile, Pug.Base PLAYER_DISTANCE_TO_LOAD/UNLOAD): the server
            //     force-loads chunks within 200 tiles of the player and unloads past 300 — NOT
            //     shrinkable by any setting (defaultSimDistance/SimulationDistance are dead) — so a
            //     placed container within 200 is a live, queryable entity.
            //   • BUT empirically (DIAG maxSeen/minGhost) base containers left the *observed* scan
            //     set at ~91-115 — well below 200, matching no named constant (best explanation:
            //     DOTS archetype-chunk unload granularity + camera-frame offset). The inference is
            //     "unobserved ⇒ destroyed", so it must stay below where observation is RELIABLE
            //     (~91), NOT below the 200 load radius. The old 180 conflated "loaded" (200) with
            //     "observed" (~91) and pruned loaded-but-unobserved containers in the 91-180 band
            //     as the player walked away — the K collapse Iter-41 fixed.
            // 48 sits well below BOTH (~91 observed dropout and the 200 hard floor) and far exceeds
            // destruction range (you must stand next to a container to destroy it). It is
            // INDEPENDENT of AnchorRadius (which only shares the 48 *default* and is user-settable
            // to 96): it must stay under the observed-dropout regardless of AnchorRadius.
            // Iter-44: the radius is handed to the ledger, which owns the "would this scan have
            // seen that tile" test and applies it to BOTH removal paths — the per-tile merge and
            // the prune. They act on DISJOINT tile sets (every observed key joins liveKeys, which
            // the prune skips), so they share this premise but never the same tile.
            const float PruneRadius = 48f; // the "loaded" half (player-near); anchor-cover is the "observed" half

            // Iter-44: ONE call does the whole snapshot — merge every observed tile, then prune.
            // The ledger owns every rule; the scanner hands over only what it uniquely knows (the
            // two accumulators, which tiles carried an observed CONTAINER, the player position,
            // its own anchor gate, and whether the streaming grace has passed) and gets back
            // everything that was removed. `liveKeys` is FILLED here for BuildView below.
            // This replaces Iter-43's three separate writers — SetLiveContainer / SetLiveAux /
            // ClearAux — and with them two hand-kept-in-step flush loops plus a reconcile pass:
            //   • the "skip empty aux dicts" guard is gone. It existed only because SetLiveAux
            //     REPLACED, so an ungated empty write was a deletion; an empty observation is now
            //     just an observation and goes through the same rule as any other.
            //   • the `ClearAux` reconcile is gone. Its job — dropping stale aux from a tile that
            //     was re-observed WITHOUT aux — is now part of the merge rule, and STRICTER than
            //     the old block, which needed only allowPrune.
            //   • `containerTiles` stops being a universal confirmation predicate. It confirms
            //     CONTENTS only, which is all it ever meant: it is filled solely in the
            //     `isContainer` branch, so a cattle/paint aux tile (a station tile carrying
            //     CraftingCD, or a plain placeable) reached it only by co-location with an
            //     unrelated chest — effectively never, and never for a reason connected to that
            //     tile's aux, so the aux could not shrink and a stale colour survived restarts.
            //     It is still passed, because for a tile that HAS an observed container the
            //     buffer is authoritative: absence there is confirmed, not merely inferred.
            var applied = ledger.ApplyScan(
                scan,
                placedScan,
                auxScan,
                containerTiles,
                havePlayer,
                playerPos,
                PruneRadius,
                key => WithinAnchor(anchors, PossessionLedger.KeyX(key), PossessionLedger.KeyZ(key), r2),
                allowPrune,
                liveKeys
            );

            // Cadence bookkeeping — used by the anomaly suppression below and by the DIAG dt=
            // field. Deliberately after the early world-null return: a run of scans with no world
            // does not advance the clock, so the next real scan correctly reads as "after a gap".
            float sinceLast = _lastScanRt > 0f ? nowRt - _lastScanRt : 0f;
            bool firstPostGrace = allowPrune && !_prevAllowPrune;
            _lastScanRt = nowRt;
            _prevAllowPrune = allowPrune;

            ReportAnomalies(firstPostGrace, sinceLast, lcBefore, ledger.TileCount, applied);

            // Iter-16.1: any skin currently owned (carried/active/container) is collected
            // forever. Iterate the live carried aux + every scanned tile's aux.
            if (pets != null)
            {
                void MarkFrom(Dictionary<long, int> a)
                {
                    foreach (var kv in a)
                        if (kv.Value > 0)
                        {
                            int oid = DiscoveredState.KeyObjectId(kv.Key);
                            int sub = DiscoveredState.KeyVariation(kv.Key);
                            // Iter-41: aux now also carries cattle/paint keys; only pet-skin keys
                            // belong in the PetCollection ledger (cattle/paint use CK discovery).
                            if (ItemChecklistMod.Catalog != null && ItemChecklistMod.Catalog.IsPetSkinEntry(oid, sub))
                                pets.MarkCollected(oid, sub);
                        }
                }
                MarkFrom(carriedAux);
                foreach (var kv in auxScan)
                    MarkFrom(kv.Value);
            }

            ledger.SetCarried(carried);
            ledger.SetCarriedAux(carriedAux);
            float dTLoop = diag ? Time.realtimeSinceStartup : 0f;
            var view = ledger.BuildView(liveKeys);
            if (diag)
            {
                float dTEnd = Time.realtimeSinceStartup;
                int lc = ledger.TileCount,
                    lp = ledger.PairCount;
                Debug.Log(
                    $"[ItemChecklist] DIAG scan total={(dTEnd - dT0) * 1000f:F1}ms "
                        + $"(world={(dTWorld - dT0) * 1000f:F1} setup={(dTAnchors - dTWorld) * 1000f:F1} "
                        + $"loop={(dTLoop - dTAnchors) * 1000f:F1} build={(dTEnd - dTLoop) * 1000f:F1}) "
                        + $"interval={ModConfig.ScanIntervalSeconds:F0}s dt={sinceLast:F2}s "
                        // Iter-43: report the TRANSITION, not just the endpoint. The old line
                        // printed ledgerC/pairs only after every mutation, so a collapse was
                        // visible solely by hand-diffing two consecutive lines and the pre-scan
                        // value was never shown at all. A single line reading
                        // "ledgerC=505->505 lostUnits=2677" would have made Iter-42 self-evident
                        // on the first far-from-base load instead of costing a month.
                        // ledgerC/pairs count DIFFERENT things: ledgerC is every remembered tile,
                        // cPairs only (tile, objectID) CONTENT pairs. An aux-only tile therefore moves
                        // ledgerC without moving cPairs. auxReduced counts aux keys REDUCED or removed,
                        // and it is not a subset of lostUnits — the two axes are disjoint.
                        // Not covered by any of them: what PruneStaleNear removed, which is reported as
                        // whole tiles (pruned=) with no per-id or per-unit breakdown.
                        + $"ledgerC={lcBefore}->{lc} cPairs={lpBefore}->{lp} pruned={applied.PrunedTiles} "
                        // Iter-44: aux removals reach a channel at all for the first time — Iter-43
                        // reported content units only, so a loss on the C-1 defect's own dimension
                        // was invisible everywhere.
                        + $"shrunkC={applied.ShrunkContentTiles} shrunkAux={applied.ShrunkAuxTiles} "
                        + $"lostUnits={applied.DroppedUnits} auxReduced={applied.AuxKeysReduced} "
                        + $"ents={ents.Length} near={dNear} anchors={anchors.Count}"
                );
                DiagDumpObjectsOnce();
            }
            _lastScanFrame = Time.frameCount;
            _lastView = view;
            return view;
        }

        // --- Diagnostics (config-gated via ModConfig.Diagnostics; default off, zero
        // overhead when off). The scan logs per-scan timing + ledger size, the save logs
        // serialize/write (PossessionStore), and once per launch the distinct counted placed
        // objects are dumped with their tags + IsWorldNature verdict — so a `nature=False`
        // placeable that is obviously wild nature (leaking past the blacklist in a new biome)
        // is visible and its tag/ID can be added to PossessionClassifier.
        private static bool _diagObjectsDumped;
        private static bool _worldNullWarned; // Iter-44: re-armed on every successful resolve (see Scan)
        private static float _lastScanRt; // realtime of the previous scan: the DIAG dt= field + the gap suppression
        private static readonly Dictionary<int, (int count, string sig)> _diagObjects = new();

        // --- Anomaly reporting (Iter-43, recalibrated in Iter-44) ---
        private static int _lastScanFrame = -1; // one scan per frame — see Scan
        private static PossessionView _lastView;
        private static bool _prevAllowPrune;
        private static int _prunedThisSession;
        private static int _shrunkContentTilesThisSession;
        private static int _auxKeysReducedThisSession;
        private static int _maxTilesSeen;

        /// <summary>Iter-44: clear the per-character anomaly state. Called when the active
        /// character GUID changes, because the cumulative detectors compare against THIS ledger's
        /// size and would otherwise carry one character's totals into the next.
        /// <para>Known gap: loading the SAME character into a different world does not change the
        /// GUID, so the totals carry over. Iter-20 established that CK's GUID-clear does not fire
        /// reliably on Save &amp; Quit, so there is no cheap signal for it. The consequence is a
        /// slightly earlier cumulative trigger, which is why that trigger also requires a NET
        /// decline rather than a gross count.</para></summary>
        internal static void ResetSessionSignals()
        {
            // Also drops the one-scan-per-frame cache: this runs before the incoming character's
            // ledger is loaded, and a cached view belongs to the outgoing one.
            _lastScanFrame = -1;
            _lastView = null;
            _prevAllowPrune = false;
            _prunedThisSession = 0;
            _shrunkContentTilesThisSession = 0;
            _auxKeysReducedThisSession = 0;
            _maxTilesSeen = 0;
        }

        /// <summary>
        /// Decide whether this scan's removals are worth a durable incident.
        ///
        /// <para><strong>Why two channels.</strong> Iter-43 shipped one, on the shrink path, with
        /// the reasoning "nobody empties five chests at once". But the largest ledger collapse this
        /// subsystem has ever actually MEASURED — Iter-41's <c>ledgerC</c> 402→0 while walking away
        /// from base — happened entirely through <c>PruneStaleNear</c>, which the detector did not
        /// watch at all. A detector calibrated to one failure while the historically real one goes
        /// unwatched is worse than none, because its silence reads as an all-clear.</para>
        ///
        /// <para><strong>Suppression, and why it is not absolute.</strong> Two situations
        /// legitimately look like an anomaly:
        /// <list type="bullet">
        /// <item>the FIRST scan after the streaming grace — every change made since the world load
        /// is confirmed at once, in one batch;</item>
        /// <item>any scan after an unusual GAP, i.e. the ledger has not tracked the world for a
        /// while: the mod was switched off via <c>ModConfig.Enabled</c> (saves continue!), the
        /// process was paused/minimised, or a stretch of scans found no ECS world.</item>
        /// </list>
        /// Iter-43's "cannot false-positive" claim was wrong on exactly these two. But suppressing
        /// them OUTRIGHT trades a false positive for a false negative in the worst possible place:
        /// the first post-grace scan is the ONLY scan on which a load-time contents bug can strike
        /// (a removal requires <c>pastGrace</c>), it is the shape Iter-42 actually had, and it
        /// recurs after every teleport — <c>_possessionPlayableTime</c> is reset whenever the world
        /// stops being playable. So the contents channel keeps a much higher OVERRIDE bound that
        /// reports even on a batched scan.</para>
        ///
        /// <para><strong>Why the thresholds scale.</strong> "Five tiles in one scan" was calibrated
        /// at the 3 s default cadence, but Iter-38 made the interval user-settable up to 30 s, and
        /// ten times the window contains ten times the ordinary activity. Capped at 4× so a slow
        /// cadence cannot disable the detector outright.</para>
        ///
        /// <para><strong>Aux is a reported number, never a trigger.</strong> Repainting a row of
        /// furniture, or a herd drifting so its nearest anchor changes, reduces aux keys in
        /// ordinary play, and no threshold separates that from a fault. Its session total rides in
        /// the detail of any incident that IS recorded — which means an aux-only regression still
        /// ships nothing unless some other channel fires in the same session, and otherwise reaches
        /// only the default-off DIAG line. That is a known gap, accepted because the alternative is
        /// a channel that cries wolf.</para>
        ///
        /// <para><strong>The cumulative channel requires a NET decline.</strong> Gross prunes are
        /// not a fault signal: Iter-43's own verification measured "8 tiles removed / 7 added in a
        /// single write interval" as healthy churn in a session whose ledger GREW 504→681. Counting
        /// removals alone would have reported that session, and a durable false alarm is worse than
        /// none — its noise reads as a fault exactly as its silence would read as an all-clear.
        /// The historical failure (Iter-41: <c>ledgerC</c> 402→0) was a net collapse, so that is
        /// what is tested. Note the session counters accumulate BEFORE the suppression check, on
        /// purpose: a batched scan's removals are real removals even when they are not reportable
        /// on their own.</para>
        /// </summary>
        private static void ReportAnomalies(bool firstPostGrace, float sinceLast, int tilesBefore, int tilesAfter, TilePublishResult applied)
        {
            _prunedThisSession += applied.PrunedTiles;
            _shrunkContentTilesThisSession += applied.ShrunkContentTiles;
            _auxKeysReducedThisSession += applied.AuxKeysReduced;
            if (tilesBefore > _maxTilesSeen)
                _maxTilesSeen = tilesBefore;

            float interval = ModConfig.ScanIntervalSeconds;
            bool afterGap = sinceLast > 3f * interval;
            bool batched = firstPostGrace || afterGap;
            int scale = Mathf.Clamp(Mathf.RoundToInt(interval / 3f), 1, 4);

            // The guid keeps one character's benign event from consuming another's slot: the dedup
            // set is process-wide and survives a character switch.
            string guid = ItemChecklistMod.PossessionGuid ?? "";
            string ctx =
                " ledgerC="
                + tilesBefore
                + "->"
                + tilesAfter
                + " interval="
                + interval.ToString("F0")
                + "s batched="
                + batched
                + " sessionShrunkC="
                + _shrunkContentTilesThisSession
                + " sessionAuxReduced="
                + _auxKeysReducedThisSession
                + " sessionPruned="
                + _prunedThisSession
                + " peakTiles="
                + _maxTilesSeen;

            // (a) CONTENT units lost on many places at once.
            // The two "batched" causes need different bounds, and lumping them together made this
            // blind to the only event of this class ever MEASURED: Iter-42 lost units on 5 tiles of
            // a 505-tile ledger, while a `tilesBefore / 4` override needs 126 — 25× the real
            // magnitude, growing worse with base size. So:
            //   • firstPostGrace: at a clean load the ledger SHOULD already match the world, so the
            //     legitimate shrink count is near zero. The bound stays close to the ordinary one.
            //     (The one benign mass event here is a blacklist edit shipped with a mod update,
            //     which is rare, one-off per update, and worth a line in the file anyway.)
            //   • afterGap: an arbitrary amount of unobserved play — the mod switched off, the
            //     process suspended — genuinely needs a high bound.
            int trigger =
                firstPostGrace ? Mathf.Max(5, 2 * scale)
                : afterGap ? Mathf.Max(20, tilesBefore / 4)
                : 5 * scale;
            if (applied.ShrunkContentTiles >= trigger)
                PossessionIncidentStore.Record(
                    PossessionIncidentStore.Shrink,
                    PossessionIncidentStore.Shrink + ":" + guid + ":" + PossessionIncidentStore.MagnitudeBucket(applied.ShrunkContentTiles),
                    "tiles=" + applied.ShrunkContentTiles + " units=" + applied.DroppedUnits + " auxReduced=" + applied.AuxKeysReduced + ctx,
                    $"{applied.DroppedUnits} owned unit(s) vanished from {applied.ShrunkContentTiles} separate places "
                        + "(containers or other tracked objects) in a single scan. That is expected if you just emptied "
                        + "several containers, or if automation is moving items out of them; otherwise it may be a "
                        + "tracking bug, so please report this file."
                );

            // (b) the prune took an implausible SHARE of the ledger in one scan.
            if (!batched && applied.PrunedTiles >= Mathf.Max(5 * scale, tilesBefore / 4))
                PossessionIncidentStore.Record(
                    PossessionIncidentStore.Prune,
                    PossessionIncidentStore.Prune + ":scan:" + guid + ":" + PossessionIncidentStore.MagnitudeBucket(applied.PrunedTiles),
                    "pruned=" + applied.PrunedTiles + ctx,
                    $"{applied.PrunedTiles} remembered places were forgotten in a single scan. That is expected if you just "
                        + "dismantled part of your base; otherwise your owned counts may drop, so please report this file."
                );

            // (c) a NET drain across the session. (b) cannot see this: Iter-41's collapse removed a
            // modest number of tiles per scan over many scans, which is why it needed a walk to
            // reproduce. The net test is what keeps ordinary remodelling out.
            // The removal count is prunes OR merge-emptied tiles: a tile also disappears when a
            // merge drops its last content and last aux, and that is not a prune, so a drain
            // delivered entirely through the merge path satisfied the net test and was then blocked
            // by a prune-only counter forever.
            bool netCollapse = _maxTilesSeen >= 40 && tilesAfter <= _maxTilesSeen / 2;
            int removedTotal = _prunedThisSession > _shrunkContentTilesThisSession ? _prunedThisSession : _shrunkContentTilesThisSession;
            if (netCollapse && removedTotal >= Mathf.Max(20, _maxTilesSeen / 2))
                PossessionIncidentStore.Record(
                    PossessionIncidentStore.Prune,
                    // Bucket on the DEPTH of the collapse, not on the removal total: that total only
                    // ever grows, so its bucket pinned at "200+" and no further drain report could
                    // ever be minted for the character — and a deduped Record reaches no channel at
                    // all, not even the log. One legitimate remodel early on therefore used to blind
                    // the only cumulative detector for the rest of the session.
                    PossessionIncidentStore.Prune
                        + ":drain:"
                        + guid
                        + ":"
                        + PossessionIncidentStore.MagnitudeBucket(100 - (tilesAfter * 100 / Mathf.Max(1, _maxTilesSeen))),
                    "prunedTotal=" + _prunedThisSession + ctx,
                    $"the number of remembered places has fallen to {tilesAfter} from a peak of {_maxTilesSeen} this "
                        + $"session, with {_prunedThisSession} forgotten and {_shrunkContentTilesThisSession} emptied along "
                        + "the way. If you did not dismantle that much, your owned counts may be draining, so please "
                        + "report this file."
                );
        }

        private static void DiagRecordPlaced(int id, ObjectInfo info)
        {
            if (_diagObjectsDumped)
                return;
            if (_diagObjects.TryGetValue(id, out var r))
            {
                _diagObjects[id] = (r.count + 1, r.sig);
                return;
            }
            string tags = "";
            if (info.tags != null)
                foreach (var t in info.tags)
                    tags += (int)t + ",";
            bool craft = info.requiredObjectsToCraft != null && info.requiredObjectsToCraft.Count > 0;
            bool nature = PossessionClassifier.IsWorldNature(id, info);
            _diagObjects[id] = (1, $"craft={craft} nature={nature} tags=[{tags}]");
        }

        private static void DiagDumpObjectsOnce()
        {
            if (_diagObjectsDumped || _diagObjects.Count == 0)
                return;
            _diagObjectsDumped = true;
            foreach (var kv in _diagObjects)
                Debug.Log($"[ItemChecklist] DIAG placed id={kv.Key} count={kv.Value.count} {kv.Value.sig}");
            Debug.Log($"[ItemChecklist] DIAG placed distinct={_diagObjects.Count} (nature=True ones are excluded from path #3)");
        }

        private static bool WithinAnchor(List<Vector2> anchors, float x, float z, float r2)
        {
            for (int i = 0; i < anchors.Count; i++)
            {
                float dx = anchors[i].x - x,
                    dz = anchors[i].y - z;
                if (dx * dx + dz * dz <= r2)
                    return true;
            }
            return false;
        }

        /// <summary>Whether the player's pet slot holds the item of the summoned pet.</summary>
        private static bool IsInPetSlot(EntityManager em, Entity player, PetOwnerCD owner)
        {
            if (!em.HasComponent<ContainedObjectsBuffer>(player))
                return false;
            var inventory = em.GetBuffer<ContainedObjectsBuffer>(player);
            return owner.SlotIndex >= 0
                && owner.SlotIndex < inventory.Length
                && inventory[owner.SlotIndex].objectID == em.GetComponentData<ObjectDataCD>(owner.PetEntity).objectID;
        }

        private static void AddBuffer(EntityManager em, Entity e, Dictionary<int, int> totals, Dictionary<long, int> aux)
        {
            var buf = em.GetBuffer<ContainedObjectsBuffer>(e);
            for (int j = 0; j < buf.Length; j++)
            {
                var item = buf[j];
                if (item.objectID == ObjectID.None)
                    continue;
                int id = (int)item.objectID;

                // Iter-16.3: a caged animal in storage is the cattle ObjectID + auxData
                // (verified in-game: a caged RolyPoly appears as objectID 1303). Credit the
                // ADULT species (folding a caged baby); non-stackable → 1 per slot.
                if (PugDatabase.HasComponent<CattleCD>(item.objectID))
                {
                    int adult = CattleRegistry.AdultOf(id);
                    totals[adult] = (totals.TryGetValue(adult, out var cc) ? cc : 0) + 1;
                    continue;
                }

                // Iter-16.1: a pet item carries its skin in PetSkinCD aux data. Tally
                // per-(objectId, PetSkins key) so each skin's owned count is separate.
                if (PugDatabase.HasComponent<PetCD>(item.objectID))
                {
                    int skin = PetSkins.KeyOf(item.objectID, InventoryHandler.TryGetExtraInventoryData<PetSkinCD>(item, out var sd), sd);
                    long pk = DiscoveredState.PackKey(id, skin);
                    aux[pk] = (aux.TryGetValue(pk, out var pc) ? pc : 0) + 1;
                }
                // `amount` is double-purposed: stack size for stackable items, but
                // DURABILITY for equipment (tools/armor). So a single full-durability
                // hat would otherwise count as e.g. 50. Mirror CK's GetTotalAmount:
                // stackable → amount, non-stackable → 1 per occupied slot. Look up
                // stackability at variation 0 — it does not vary by variation, and a
                // non-existent (objectID, variation) combo returns null (which would
                // wrongly fall through to the durability branch for some skins).
                var slotInfo = PugDatabase.GetObjectInfo(item.objectID, 0);
                int add = (slotInfo != null && slotInfo.isStackable) ? (item.amount > 0 ? item.amount : 1) : 1;
                totals[id] = (totals.TryGetValue(id, out var c) ? c : 0) + add;
            }
        }

        private static Dictionary<int, int> Tile(Dictionary<long, Dictionary<int, int>> scan, long key)
        {
            if (!scan.TryGetValue(key, out var d))
            {
                d = new Dictionary<int, int>();
                scan[key] = d;
            }
            return d;
        }

        private static Dictionary<long, int> TileAux(Dictionary<long, Dictionary<long, int>> auxScan, long key)
        {
            if (!auxScan.TryGetValue(key, out var d))
            {
                d = new Dictionary<long, int>();
                auxScan[key] = d;
            }
            return d;
        }

        // ONE tile for all cattle colour aux this scan: the lowest packed key among the loaded
        // anchors. Deterministic, and — the point — independent of where the animals are.
        //
        // Iter-41 used the anchor NEAREST TO THE ANIMAL for this, described as "a stable per-pen
        // location (anchors don't move)". The anchors don't, but the animal does, so the nearest one
        // changes as it wanders and the key hops between tiles. Measured in-game at a farm base:
        // ~12 tiles added and ~12 removed per save interval, against only 11 aux-only tiles in
        // existence — i.e. essentially all of them, continuously. Two costs, one old and one new:
        //   • the ledger's serialized text changed on every autosave, so the Iter-31 FNV
        //     save-write-skip never fired for such a character — a silent perf regression since
        //     Iter-41;
        //   • with Iter-44's two-miss delay the vacated tile keeps its key for one more interval, so
        //     the colour was DOUBLE-COUNTED while animals moved (measured: cow/colour-2 2→4,
        //     goat/colour-1 5→6 between two saves). Over-counting is the safe direction, but it is
        //     plainly visible on the per-colour row.
        // A single tile removes both. The location carries no meaning to lose: nothing reads an aux
        // tile's coordinates — the Iter-40 tracker's reverse index goes through Contents only — the
        // tile exists purely so the aux can be remembered, persisted and pruned per tile like
        // everything else. Being an anchor, it is trivially anchor-covered, so the shrink and prune
        // premises still apply to it.
        // No migration needed: the old scattered tiles simply go stale and are pruned on the first
        // base visit after the update (two scans, per the delay), while this tile accumulates the
        // true counts.
        private static long CattleAuxTile(List<Vector2> anchors, long fallback)
        {
            bool any = false;
            long best = fallback;
            for (int i = 0; i < anchors.Count; i++)
            {
                long k = PossessionLedger.Key(Mathf.RoundToInt(anchors[i].x), Mathf.RoundToInt(anchors[i].y));
                if (!any || k < best)
                {
                    best = k;
                    any = true;
                }
            }
            return best;
        }

        private static void AddOne(Dictionary<int, int> tile, int id) => tile[id] = (tile.TryGetValue(id, out var c) ? c : 0) + 1;
    }
}
