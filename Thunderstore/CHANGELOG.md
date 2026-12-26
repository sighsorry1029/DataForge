# Changelog

## 1.4.8

- The **Comfort** grid now remembers its own column count when resized with the mouse wheel in the embedded view. Other views keep their usual layout.
- Fixed recipe and variant keys changing during startup and improved handling of recipes registered late by other mods.
- Updated YamlDotNet to 18.1.2.

## 1.4.7

- DataForge now moves pieces in batches when merging mod hammers or applying a layout. Your existing tab and piece order stays intact.
- After the first world load, DataForge skips rebuilding each item, recipe, piece or effect reference file if its contents and the game data it lists are unchanged. Missing or edited references regenerate automatically. Run `dataforge:refer all` to force a refresh.
- Reduced the time spent checking existing recipes when other mods update the recipe list.

## 1.4.6

- **If you customized 2 - Misc**, set those options again after updating. Server settings moved to **2 - Gameplay** and personal Hammer settings moved to **3 - Build Panel**. Values from the old section do not carry over.
- Choose **Comfort Panel** in **3 - Build Panel** while the Hammer menu is open. **Inside** (default) fits the breakdown beside the grid and shrinks icons to keep your column count. **Outside** keeps the usual icon size and shows a translucent panel to the right.
- The compact Comfort panel leaves more room for the list. In **Outside** mode, the header lines up with the Hammer tabs and the **Pieces** total keeps its height when you hide the panel buttons. Comfort numbers also fit smaller build icons.
- The Hammer menu now uses thinner scrollbars for categories and pieces. If you use **ZenUI**, its **Thin Scroll Bars** setting controls both lists.

## 1.4.5

- Fixed a scaling issue in the Hammer menu. If you change the resolution or GUI scale while the menu is closed, the rows in **Categories** and **Materials** now match the height and text size of **Show All** when you reopen it.

## 1.4.4

- **Show All** and search results now follow the tab and piece order in your active hammer layout. Pieces listed in multiple tabs appear once at their first position. Unlisted pieces stay at the end in their original order. Each player still sees only the pieces available to them.
- Opening **Comfort** keeps build icons the same size. The breakdown now sits to the right of the build menu and follows its position, height and theme. When the list overflows, a thin scrollbar appears. Scroll one row per wheel notch regardless of **Piece Scroll Mode**.
- In **2 - Misc**, set **Comfort Tab** to **Top** (below **Show All**, the default), **Bottom** or **Off**. **Show Comfort In Hammer** now controls only icon values, estimated gains and group highlights. If you previously turned it off to hide the category, set **Comfort Tab** to **Off** as well.
- The comfort panel now uses Valheim's translation for Shelter. The English fallback shows **Shelter +0** outdoors. Existing custom translations are preserved.

## 1.4.3

- Open **Categories → Comfort** below **Show All** to see the comfort pieces available on your current build tool, grouped by type and sorted by value. Pieces stay in their usual categories, and your hammer layout files stay unchanged.
- The right panel shows your current comfort, the shelter bonus and which nearby pieces count. Hover over a piece to highlight the one contributing to its group.
- Orange numbers show each piece's value. Green **+N** shows the estimated gain if the piece is active and in range. For example, a 5-point chair adds **+2** when a 3-point chair already counts. The client setting **Show Comfort In Hammer** controls both the category and the badges.
- Updated the bundled ServerSync library for Valheim 1.0.32 to prevent temporary work queues from accumulating as players connect.

## 1.4.2

- Item, piece and recipe reference generation now checks the resource map once per sort and reuses property lookups. Changes to the map are picked up on the next generation.
- Profiles that use the same Valheim save folder can reuse verified icons downloaded from servers. Cleanup protects active and pending icons, removes unused entries after 90 days and limits the cache to 64 MiB and 2,048 images when possible.
- Automatically rendered icons stay in each profile. Their cache keys now include the game version and a longer fingerprint. Old entries in the new format expire after 90 days of inactivity.

## 1.4.1

- Eligible mod hammers now merge into the vanilla Hammer by default. Set **Auto Merge Mod Hammers** to **Off** to keep the tools separate. Existing settings keep their saved value.
- Hammer layouts replace `pieceCategory.yml`. Edit `hammerLayout.on.yml` or `hammerLayout.off.yml` to move pieces and reorder tabs or pieces within a tab. Both layouts account for installed and removed pieces. `hammerLayout.reference.yml` lists the original tools and tabs. Move any ordering from the retired `pieces.yml` field `sortOrder` into the active layout.
- Move, resize, lock, or reset the build panel in game. Scroll over the column count to fit 5–20 columns. The piece list scrolls one row by default, with page and vanilla scrolling available in the client settings. The README includes a GIF of the panel controls.
- Updated build-menu integration with SearsCatalog's pooled grid and search. Comfort and station-extension highlights now clear when controller navigation leaves a piece. Embedded PieceManager versions without custom usage tags are skipped quietly.
- Fixed **Flat** and **Reduced** upgrade costs at quality 4 and above on Valheim 1.0.30. For example, upgrading Krom to quality 4 costs 15 iron on Flat, 30 on Reduced, and 60 on Vanilla. Upgrader-only and exact-quality materials keep their own costs.
- Fixed missed YAML changes when several configuration updates arrive before the previous changes have been applied.
- Updated the package dependency to BepInExPack Valheim 5.4.2360.

## 1.4.0

- Reapply explicit cooking and fermentation conversion overrides after ValheimCuisine reloads, including unchanged synchronized settings. Existing facility contents, progress, fuel and saved state are not reset.
- Keep reference-only entries and omitted conversion lists out of this recovery. Explicit empty lists still clear conversions, and both integrations remain optional.
- Refresh VNEI search, recipe and recent-item views after reindexing while preserving navigation and filter settings. Resolve back/forward history entries against the current index.
- Validate affected conversion recipes before accepting a refreshed VNEI index, and add bounded recovery for known-state and UI refresh failures.
- Added original-DLL contract checks for ValheimCuisine 2.3.2 and VNEI 0.17.6, managed data and Harmony checks, and a manual game/server verification checklist. Actual Unity UI and multiplayer verification remains separate.

## 1.3.9

- Removed read-only attack-graph comments from item and effect references and full scaffolds. Editable fields, owner section headers, and gameplay settings are unchanged.
- Removed the linked-prefab diagnostic traversal from the plugin. Its original source and integration notes are preserved in the repository archive, outside the DLL and release packages.
- Regenerate existing references with `dataforge:refer item` and `dataforge:refer effect` to remove old comments. For existing full scaffolds, rerun the matching `dataforge:full` command. User override files are not rewritten.

## 1.3.8

- Replaced `maxStoredFuel` with `Fireplace Fuel Multiplier`, defaulting to 10. Actual and displayed capacity now scale from each refillable fireplace's original capacity; 1 restores it. Old settings are not migrated.
- Applied multiplier changes to loaded fireplaces without compounding the multiplier or changing starting fuel and burn speed. Lowering the multiplier preserves stored excess fuel until it is consumed.
- Added a safety guard for AzuCraftyBoxes 1.8.27 Shift+E fill-all calculations, preventing negative inventory or container quantities when stored fuel exceeds a reduced capacity. Its container selection and permission rules remain unchanged.
- Preserved refundable excess fuel when capacity is lowered and respected blocked drops or cancelled destruction. Documented DataForge's fuel refund separately from vanilla building-material returns.
- Added fireplace calculation and managed Harmony checks, an optional original-Azu-DLL IL check, and a manual gameplay checklist.

## 1.3.7

- Fixed compact recipe references losing Upgrader-only material classification. These requirements now retain `upgrade: ItemPrefab` instead of appearing as ordinary materials with amount 0.
- Fixed ordinary recipe materials with amount 1 being written as 0. Resource order, upgrade amounts, and exact-quality conditions are preserved.
- Added checks that generate complete recipe reference entries, serialize them, and parse them back into editable recipes, including empty lists and baseline preservation.
- After updating, regenerate recipe references with `dataforge:refer recipe`. Existing overrides are not rewritten; compare any entries copied from older references with the regenerated file.

## 1.3.6

- Fixed `startEffects` and `stopEffects` overrides losing existing prefab attachment, tracking, colour variant, and scale settings, including Burning effects remaining at their initial position. Repeated prefab entries retain their individual settings in order; new prefabs keep their default behaviour.
- Rewrote the README with a quick-start workflow, copy-ready recipe, item, piece, and effect examples, and a guide to existing per-item acquisition multipliers. Corrected recipe output, resource tuple, and Rested duration examples.
- Added managed checks for effect-list metadata copying, independent copies, omitted fields, and explicit clearing, plus an in-game verification checklist.
- Updated the packaged BepInEx dependency to `denikson-BepInExPack_Valheim-5.4.2351`.

## 1.3.5

- Added `equipment.iceSkates` and `equipment.iceShoes`, plus focused `SE_React` overrides for `minSpawnDamage` and per-level damage.
- Added recipe `noCraftOnlyUpgrade` and compact `upgrade: ItemPrefab` requirements so Forge of Potential idols remain restricted to Upgrader stations while hidden game metadata is preserved.
- Added source-free smelter conversions such as `None: FrozenFuel` and refreshed the derived no-source state without resetting fuel, queues, or RPC registration.
- Fixed status-effect damage-struct overrides that were previously discarded, including percentage modifiers and reactive per-level damage.
- Added read-only generated-reference comments for linked attack, projectile, AOE, chain, and return prefabs without exposing those prefab fields as editable overrides.

## 1.3.4

- Reduced recurring allocations while synchronized icons wait, retry, expire, or retain per-peer rate-limit state, while preserving request order, transfer limits, and disconnect cleanup.
- Simplified shared domain change tracking by removing redundant pending-state bookkeeping while preserving full and scoped apply behavior.
- Added final-DLL checks that verify ServerSync and YamlDotNet remain merged and internalized in release artifacts.

## 1.3.3

- Removed the redundant top-level DataForge build-menu tab and kept configured pieces in Valheim's existing Categories view.
- Updated vanilla piece-category discovery to read the runtime enum metadata, including the categories added in Valheim 1.0.
- Merged same-name embedded PieceManager usage tags into the matching vanilla Categories filter for whole-category moves, preventing entries such as Furniture from appearing twice after external menu refreshes.
- Generated `pieceCategory.reference.yml` from the detected piece-table and category state before DataForge moves and ordering are applied.

## 1.3.2

- Updated DataForge for Valheim 1.0.7, including the bundled ServerSync constant access, crafting and cooking state propagation, PieceTable integration, Build UI integration, and compilation against the installed original game assemblies with build-time access generation.
- Added a dedicated DataForge category list to Valheim 1.0's build menu while preserving the four vanilla lists, category order and labels, search and favorites behavior, comfort badges, refreshes, and lifecycle cleanup.
- Added the Deep North resource tier and verified prefab mappings to the default resource map. Kept Writhan resources in Swamp, Hook in Mistlands, and the lava blob trophy in Ashlands, and documented safe merging for existing customized maps.
- Made generated-reference asset ownership deterministic by accepting only unique embedded-resource or complete-token matches, preserving ambiguous same-name owners, and refreshing mappings when bundle instances or resources change.
- Expanded compatibility, logic, API, and transpiler checks for original client and dedicated-server assemblies, Harmony targets, crafting and cooking signatures, asset ownership, and the final merged plugin.
- Updated the packaged BepInEx dependency to `denikson-BepInExPack_Valheim-5.4.2350`.

## 1.3.1

- Removed temporary recipe-list allocations when checking for external recipe-object changes, preserving recipe identity, order, and null handling.
- Avoided duplicate prefab cleanup during VNEI refreshes when DataForge's cleanup is the only installed prefix. Keep the original early cleanup when other prefixes are present or patch inspection is unavailable.
- Simplified piece visual application so scale, material, and icon handling follow one explicit sequence while preserving warnings and failure behavior.
- Connected `DeployToGame=true` to Debug builds so the final merged plugin DLL is copied to the configured game folder after successful compilation and merging.
- Included the public API check project in the solution and documented Debug validation, local deployment, and merged-DLL checks.
- Updated release-package validation to require the bundled API documentation alongside the existing package files.

## 1.3.0

- Added the public read-only `DataForgeApi` v1 for items, recipes, pieces, status effects and localization: immutable local state/revisions, affected-key/full-refresh notifications, configured override queries, and actual item/effect clone-source queries.
- Coalesce notifications after runtime application, isolate subscriber failures, distinguish applied/failed/reset states, and invalidate state at world boundaries. Preserve the synchronous status-effect ownership API and server authority.
- Added integration documentation and automated API/merged-assembly checks. No public mutation or YAML-writing API is introduced.

## 1.2.6

- Repaired clearly cross-wired labels on externally managed Hammer categories while preserving vanilla labels, localization tokens, and unknown third-party display names.
- Added a status-effect clone example using `icon: item:MeadHealthMinor` to the generated override YAML header.

## 1.2.5

- Added the server-side `dataforge:refer` command for regenerating individual or all compact references and allowed authenticated dedicated-server administrators to run both reference and full-scaffold commands remotely.
- Made generated references content-driven and deterministic, removed stale reference-state caches, refreshed material and mod-owner lookups, kept unchanged files untouched, and excluded stale item, piece, and status-effect baselines from later worlds.
- Fixed multiplied crafting outputs to validate inventory capacity for the full adjusted amount before crafting, preventing partial or lost output when only the vanilla amount would fit.
- Hardened configuration and domain file-watcher recovery with persistent five-second recreation retries, safe source-of-truth transitions, and cleanup that prevents failed watcher creation from leaking resources.
- Simplified piece override application around one consistent configuration snapshot, stabilized owner-managed category ordering, and isolated recipe or VNEI refresh failures so unrelated entries continue to apply.
- Expanded the built-in biome resource map with missing keys, trophies, crops, mushrooms, and boss resources, and classified pickaxes separately from axes in generated sorting.

## 1.2.4

- Added server-synced `fermenter.requiresRoof` and `fermenter.requiresCover` piece overrides so the vanilla roof and 70% cover requirements can be controlled independently.
- Applied requirement changes live to existing fermenters, kept new spawns consistent, and restored vanilla behavior when the fields or piece overrides are removed.
- Documented the fields in the default override comments and full scaffold while keeping them out of compact piece references.

## 1.2.3

- Coalesced DataForge-configured Hammer pieces into the existing tab with the same displayed name used by non-DataForge pieces, avoiding duplicate tabs created from independently allocated category IDs.
- Re-resolved configured Hammer category identity only after configuration, build-mode, availability, or category changes, while retaining the final post-framework reconciliation without periodic polling.
- Preserved ambiguous external categories instead of merging them arbitrarily and removed only empty category slots inserted by DataForge.

## 1.2.2

- Stabilized configured Hammer categories and tab ordering against later Jotunn and embedded PieceManager refreshes with a scoped, allocation-free final reconciliation pass.
- Preserved external category ownership and labels, repaired missing HUD tab slots, and avoided local custom-category ID collisions with categories already used by piece prefabs.
- Made piece startup and world-transition category restoration deterministic, with bounded availability refresh retries and failure isolation for unrelated configured pieces.

## 1.2.1

- Added server-authoritative PNG synchronization for explicit item, piece, and status-effect icons using content-hash manifests, missing-only transfers, persistent client caching, and live change or removal reapplication.
- Bounded and isolated icon transfer, validation, retry, disk, and texture-memory failures so one bad asset cannot block unrelated definitions or leave clients retrying indefinitely.
- Made fermenter, cooking-station, and smelter resources and conversions validate before commit, preventing unresolved references from leaving partially applied runtime state.
- Hardened file-watcher recovery, source-of-truth setup, world cleanup, recipe validation, acquisition multiplier patches, and generated artifact writes so failures remain scoped and recover live where possible.
- Changed compact item references to emit `toolTier`, including tier `0`, only for axe and pickaxe skill items.

## 1.2.0

- Added stable numbered recipe identities so multiple recipes for the same result, including recipes with identical runtime names, are all written to references and can be overridden independently.
- Made recipe application transactional: unresolved crafting stations or resources keep the safe existing state, and newly added recipes are registered only after complete validation to prevent accidental free crafting.
- Made recipe removal and restoration fully live, refreshed connected clients' crafting UI correctly, isolated per-recipe failures, and reapplied overrides after external mods rebuild recipe objects.

## 1.1.11

- Added top-level item `toolTier` overrides with baseline restoration and live synchronization, while omitting the vanilla minimum tier `0` from compact references.

## 1.1.10

- Deferred server-synced `item:` status-effect icon validation until both effect and item payloads are ready, avoiding transient missing-item warnings while preserving genuine unresolved-reference diagnostics.

## 1.1.9

- Stopped rebuilding ObjectDB item registers during shutdown restoration, avoiding cleanup warnings when Unity has already destroyed a registered prefab.

## 1.1.8

- **Breaking:** Removed item `visual.color` and `visual.emission`. Existing item YAML must remove these keys and select an existing donor with `visual.material` instead.
- Hardened cloned-item and status-effect reloads by ordering clone dependencies, blocking cycles, rebinding dependent references, and deferring network-unsafe clone identity changes until the next world.
- Made startup, shutdown, and world transitions fault-isolated and ownership-safe across overrides, localization, icons, and VNEI refreshes.
- Improved piece reload cleanup and visual ownership so DataForge-managed components are removed only when unused and later visual changes made by other mods are preserved.
- Corrected generated reference defaults, ObjectDB cache invalidation, and station-extension spacing behavior.
- Avoided a HarmonyX type lookup warning when the optional MagicPlugin dependency is not installed.
- Reworked Thunderstore and Nexus packaging to synchronize the source manifest with the DLL version before staging, validating, and atomically promoting release archives.

## 1.1.7

- Replaced the rarely used `extraAmountOnlyOneIngredient` recipe resource value with an exact-quality upgrade field, allowing requirements such as `SurtlingCore: 0, 5, 2`.
- Added automatic reference and full-scaffold detection for exact-quality requirements supplied by compatible recipe frameworks.
- Added the synced `Upgrade Material Scaling` setting with Vanilla, Flat, and Reduced modes while leaving exact-quality and custom-calculated requirements unchanged.

## 1.1.6

- Added `stats.maxStats: health, stamina, eitr` for stackable maximum-stat bonuses on any active status effect, with localized tooltip lines and zero-value reference pruning.
- Added MagicPlugin compatibility that maps native maximum-Eitr and Eitr-regeneration bonuses into `stats.maxStats` and `stats.regenMultiplier`, while preserving native behavior until explicitly overridden.
- Removed the specialized `healthUpgrade` status-effect schema in favor of the generic `stats.maxStats` field.

## 1.1.5

- Hardened server-synced localization across language changes, reconnects, world transitions, and live YAML reloads while preserving later token changes made by other mods.
- Added strict validation and size limits to the versioned localization payload so invalid or excessive data keeps the last-known-good configuration.
- Added source file and line numbers to server-side validation messages for item, recipe, piece, status-effect, and piece-category YAML.

## 1.1.4

- Added whole-category moves between build tools through `pieceCategory.yml`, including optional localized labels and exact-name merging into existing destination tabs.
- Made category moves reversible, hid emptied source tabs, and kept individual `pieces.yml` `pieceTable` assignments as the final priority.
- Improved category YAML validation to support one order/label entry plus multiple source mappings, reject ambiguous conflicts, and document explicit empty sections such as `GB_Parchment_Tool: []`.

## 1.1.3

- Added `pieceCategory.yml` and `pieceCategory.reference.yml` for per-hammer category ordering and localized display labels.
- Improved exact, case-sensitive category discovery so categories added by PieceManager, Jotunn, and other mods keep stable names instead of shifting to numeric tabs.
- Added Homestead compatibility by leaving its category owner-managed, excluding it from DataForge category overrides, and keeping its tab last.

## 1.1.2

- Removed DataForge's built-in startup and lobby profiler now that loading diagnostics are available in the standalone LoadTimeProfiler patcher.
- Delayed reference and full-scaffold generation until the required game databases and piece tables are ready, avoiding premature or repeated generated-artifact work.
- Skipped full baseline scans when an unchanged reference-state cache can be reused.
- Reduced global item stack and weight multiplier overhead by keeping lightweight multiplier baselines separate from full item override baselines.
- Refreshed targeted item, recipe, status-effect, and piece baselines when game database prefab instances are replaced across world transitions.

## 1.1.1

- Improved incremental override reloads so only changed entries are reapplied while invalid YAML and localization payloads keep the last-known-good configuration.
- Restored item, recipe, status effect, piece, PieceTable category, visual, and localization state cleanly across world and dedicated-server transitions.
- Hardened DataForge-created item, recipe, and status-effect ownership so same-name objects supplied by other mods are not removed during cleanup.
- Improved auto-icon cache invalidation, config reload coalescing, component topology refreshes, and first-apply consistency after reconnecting.

## 1.1.0

- Added automatic custom hammer category creation for piece overrides, so entries like `category: Storage` can create usable hammer tabs.
- Reduced effect reference noise by hiding no-op `healthOverTime` and `attackDamage: None` entries.
- Optimized hammer category normalization and consolidated ZNetScene startup handling.

## 1.0.11

- Fixed global item stack and weight multipliers restoring full item baselines on unrelated items.
- Kept stack and weight multiplier application independent so each option only touches its own field.
- Improved compatibility with mods that patch item durability or other shared item fields at runtime.

## 1.0.10

- Fixed item attack health percentage costs being clamped to 1%, which could make BloodMagic weapons consume far less health than intended when applied through DataForge.
- Clarified item attack `cost` comments so the fourth value is documented as a percent value, e.g. `40` means 40%.

## 1.0.9

- Added `visual.scale` for item attach/drop meshes while keeping `icon: auto` snapshots readable.
- Added status-effect icon reuse with `icon: item:ItemPrefabName`.
- Removed item attack `projectile` and `spawnOnTrigger` YAML fields to keep attack overrides focused.

## 1.0.8

- Added item attack projectile overrides for primary and secondary attacks.
- Added full scaffold and reference output for `projectile: prefab, velocity, velocityMin, count, accuracy, accuracyMin`.
- Kept default projectile tuples hidden from compact reference files.

## 1.0.7

- Added `spawnOnTrigger` support for primary and secondary item attacks.
- Improved auto icon cache invalidation with renderer fingerprints and stale cache pruning.
- Fixed auto icon snapshots blending together when multiple icons are generated in the same startup pass.
- Clarified recipe YAML header examples for result amounts and suffixed recipe keys.

## 1.0.6

- Changed DataForge's VNEI compatibility lookup to resolve only the required VNEI types from the VNEI plugin assembly.
- Reduced HarmonyX reflection warnings caused by VNEI's optional EpicLoot compatibility type when EpicLoot is not installed.

## 1.0.5

- Delayed item, recipe, piece, and status-effect override application until the game data is fully ready.
- Improved status-effect VFX/SFX prefab resolution for effects referenced by other status effects.
- Suppressed missing custom icon warnings on headless dedicated servers.
- Improved status-effect clone cleanup and refresh across reloads and world transitions.

## 1.0.4
- Added tooltip lines for status-effect attack damage and skill experience modifiers.
- Added localization defaults and improved missing localization fallback for status-effect tooltips.
- Added piece scale and visual material overrides, plus `stationExtension: None` support.
- Added automatic VNEI reindexing after DataForge item, recipe, and piece changes.
- Improved piece crafting-station component overrides for adding and removing DataForge-managed stations.

## 1.0.3

- Added a client-side hammer highlight for crafting stations and their station extensions.
- Changed the weight multiplier option to apply to all item weights while preserving explicit item YAML `weight` overrides.
- Kept stack multiplier behavior limited to stackable items.

## 1.0.2

- Changed the mod author/GUID to `sighsorry.DataForge`.

## 1.0.1

- Removed dynamic loading of `UnityEngine.ImageConversionModule` from item and status-effect icon loaders.
- Added a static `UnityEngine.ImageConversionModule` build reference so custom icon loading and auto-icon cache PNG export keep working without runtime module probing.
- Improved package validation compatibility for Thunderstore by avoiding dynamic Unity module loading.
- Added status-effect ownership interop support so DataForge-owned status effects can be treated as exclusive by companion mods.
- Improved hammer comfort UI behavior, including same comfort-group highlighting and hidden-piece masking compatibility.
- Documented `stationExtension` add/remove behavior for piece overrides.

## 1.0.0

- Initial public release of DataForge.
