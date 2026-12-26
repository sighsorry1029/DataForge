# DataForge checks

Build and deploy the final merged Debug DLL:

```powershell
dotnet build DataForge.sln -c Debug -p:DeployToGame=true
dotnet run --project tests/DataForge.LogicChecks -c Debug --no-build
dotnet run --project tests/DataForge.ApiChecks -c Debug --no-build -- bin/Debug/DataForge.dll
```

The two compatibility tools are standalone projects so ordinary pure-logic tests do not acquire game/Harmony dependencies. Use original game Managed directories, including preserved client and dedicated-server snapshots; never point these checks at compile-only/publicized references.

```powershell
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Valheim\valheim_Data\Managed'
$core = 'C:\Program Files (x86)\Steam\steamapps\common\Valheim\BepInEx\core'
dotnet run --project tests/DataForge.GameCompatibilityChecks -- check bin/Debug/DataForge.dll $managed $core
dotnet build tests/DataForge.TranspilerChecks -c Debug
& tests/DataForge.TranspilerChecks/bin/Debug/net48/DataForge.TranspilerChecks.exe bin/Debug/DataForge.dll $managed $core
# Optional: also verify the original IL of the supplied AzuCraftyBoxes DLL.
# Append its path as the fourth argument to the same executable.
dotnet run --project tests/DataForge.DomainChecks -c Debug -- bin/Debug/DataForge.dll $managed $core
```

- `GameCompatibilityChecks` uses Mono.Cecil 0.11.6 under .NET 8. It resolves direct game method/field instructions, checks literal/static mismatches, and checks explicit class/method Harmony target signatures and argument/field/result injection. It reports dynamic optional-mod targets separately. It also contains the reproducible, source-hash-pinned ServerSync adaptation described in `Libs/ServerSync.README.md`.
- `TranspilerChecks` uses .NET Framework 4.8 and the installed Harmony/Cecil pair. It reads original game IL symbolically and executes DataForge's two transpilers, checks the four craft calls, unchanged upgrader/refund calls, one capacity replacement, label preservation and replacement stack signatures including `cheated`/`pickedUp`/`dropIfFullInv`. It initializes the new cached reflection accessors against original game declarations. It does not execute emitted game code or fake Unity instances. The installed Harmony/MonoMod does not support this test under .NET 8; keep the separate net48 runner.

## Compact reference exports

DomainChecks counts serializer calls against the merged DLL. It covers repeated exports, forced regeneration, changes in all four domains, owner and row order, missing or edited YAML, and a damaged or unavailable cache.

For a runtime check, start the same host or dedicated server twice with the same DLL and content. Compare the four compact references and their modification times. The hashes in `BepInEx/cache/DataForge` can be deleted safely. Change a registered recipe or remove a mod and check that the affected references update. Use `dataforge:refer all` to compare the automatic results with a forced export.

## Hammer layout

LogicChecks covers name collisions, shared registrations, ordered moves and a group of 1,396 incoming pieces. It checks how often the list code asks for a name. Unity object lifetimes and category guards still need a world check.

DomainChecks exercises the merged full-layout codec and catalog reconciliation, including invalid files, exact row order, deliberate omissions, custom rows, tool transfers and mod installation/removal.

For a runtime check, use a disposable world with Odin's Kingdom. Start with both mode files containing {} or let the game create them. Toggle **Auto Merge Mod Hammers** and verify `GB_Large_Gate` moves between its original tool and the vanilla Hammer. Compare the contents and modification time of `hammerLayout.reference.yml` across toggles. Edit each mode's YAML and check that only the selected file changes the menu. Try an invalid file during a switch, then fix it. The last valid mode and layout should stay together until the fix loads.

In the Categories menu, remove `piece_chest_wood` from Furniture and add it to Decor. Check Storage and Show All still include it. Reorder complete tab blocks, add a custom row, try an unavailable piece and restore defaults with {}. Restart after removing and reinstalling a building mod. Check both files for catalog changes and confirm the other edits survive. Repeat with Infinity Hammer and check its pinned tools plus Materials, Recent and Favorites. For multiplayer, change the host's config while a player is connected, reconnect, and verify the server's active rules and the player's unlocks. Try local files with different contents on the client.

Open and close the Hammer at 1280×720 with GUI scale at 100%. Switch to 1920×1080 and reopen it. Check that **Show All**, **Comfort** and **Misc.** have equal row heights and text sizes. Repeat in reverse, then change only GUI scale between 80% and 125% while the menu is closed. Switch to Materials and back to check buttons reused across lists.

With DataForge alone, check that both Hammer scrollbars are 4 UI units wide while open and return to their original widths and positions on close. Repeat with ZenUI's **Thin Scroll Bars** enabled and disabled, rejoining the world after each change. Both bars should follow ZenUI in either case. Switch between Categories, Recent and Favorites at 5, 12 and 20 columns and check that the grid keeps the selected column count.

With a fresh profile, set **Show All** to 14 columns. Open **Comfort** with **Comfort Panel** set to **Inside** (default). It should start at 14. Scroll the column control to 9. Switch to **Outside** without closing the menu and check that the contributions stay the same and the count returns to 14. Set it to 12. Check that ordinary categories and **Outside** use 12 and **Inside** still uses 9. Check both the label and a full row of icons. Repeat after reopening the menu and restarting the game.

Resize to the minimum and back, scroll the list and repeat the switch. Inside should fit beside the grid, clear of the footer. Outside should restore the full grid width and align the translucent panel with the visible wooden frame. Check the grid width and normal column count again after leaving the tab or disabling **Comfort Tab**.

In **Outside**, check that the line below the shelter bonus aligns with the Hammer tab underline and the bottom of the panel follows the wooden frame. Switch **Panel Buttons** between **On**, **Auto** and **Off** at 80%, 100% and 125% GUI scale. Hiding the buttons should expand the Hammer grid while the Comfort subtotal keeps the same height and position.

For **Show All**, put a custom tab with two unlocked pieces in reverse order above Crafting. Leave one of them in Crafting as well. Remove two other pieces from all tabs. Check that the first two lead the grid once each, the omitted pair stays in its original order at the end, and repair and remove stay in place. Swap the tabs while the menu is open. Check the new first occurrence, search results, locked pieces, and that moving Comfort leaves the order unchanged. Switch to a tool without categories and check its original order.

With Artisan Mastery 1.1.2 and Odin's Kingdom 1.6.3 installed, compare the original tools and the merged Hammer with empty YAML. With all pieces available, Distant Origins Decor contains 68 Artisan pieces and Stone Building contains 87 Odin pieces. Check that the three Artisan workstations remain in Crafting and Distant Origins. Repeat with the two PieceManager constructor postfixes applied in reverse order. Hide a recipe, explicitly add one Odin gate to the Artisan tab, then clear the rule. Verify the original-tool reference and Show All throughout.

Open the modern build menu with several rows of unlocked pieces. Left-drag the panel background, an empty grid cell and the bottom margin. Start a drag on a piece, tab, search field, scrollbar and column button, and verify the window stays put. Scroll with the wheel over empty space. Turn off Move Panel and verify empty-grid drags scroll again. Scroll up and down over the column count. Check that one notch changes one column, and scrolling past 5 or 20 keeps the list in place. Drag the lower-right arrow at 5, 12 and 20 columns. Count the icons in a full row, check that the last icon reaches the right padding and that controller navigation moves down one row. Filter to three pieces and clear the search. The icons should keep their size as the scrollbar hides and reappears. Reopen at a non-default size and repeat with SearsCatalog's pooled grid. When AAABuildMenu supplies its own modern grips, check only one set responds.

In Configuration Manager, check that **3 - Build Panel** lists **Panel Buttons**, **Piece Scroll Mode**, **Show Comfort In Hammer**, **Comfort Tab**, **Comfort Panel** and **Highlight Station Extensions In Hammer** in that order. Position, size, movement, lock state and column count stay hidden. Toggle both highlight settings and check that the window stays in place.

Set **Panel Buttons** to **Auto**, approach each corner separately, then drag the resize grip out of its corner. At different HUD scales the piece viewport should sit two screen pixels above both pairs. In Off, check that all four buttons release their space and input. Reopen and confirm the saved layout and lock state.

Move and resize the window and change the column count. Lock it from the left corner. Check that panel drags and reset are disabled while wheel, piece selection and list scrolling still work. Unlock and reset. The two geometry offsets should return to zero and the column count should stay put. Repeat with SearsCatalog's own initial geometry and with Move Panel set to Off in the local config.

With SearsCatalog installed, search for a piece by its current name. Keep the menu open while renaming the piece in YAML, then change its ingredients and rename one ingredient in item YAML. The existing query should update after each save. Remove the overrides with the menu closed and check the original terms after reopening. Hover a chair, then a workbench, then leave the grid. Check the matching comfort group, the workbench extensions, and that highlights clear. Repeat the hover check without SearsCatalog.

With a controller, scroll down, focus a comfort piece and return to the already selected category. Its group highlight should clear, the comfort numbers should stay visible and the piece list should keep its scroll position. Repeat with a workbench and its extensions, then focus a piece again. Check both the native grid and the SearsCatalog pool.

With SearsCatalog's pool active, use a non-default column count. Close the menu, reopen it and check the full row count. Quit or log out with the menu still open. Check the log for exceptions from build panel cleanup or pooled button rendering.

In a long piece list, turn the wheel one notch over an icon and over empty grid space. **Piece Scroll Mode** defaults to **Row**. The next row should take the previous row's place at both 5 and 20 columns. Switch to **Page** with the menu open, resize the window and check that each notch moves the visible list height. Switch to **Vanilla** and compare wheel distance with the original menu. Repeat with SearsCatalog and check the category list scrolls the same distance in all three modes.

## Cuisine and VNEI compatibility checks

Append the original Cuisine and VNEI DLL paths to DomainChecks. The supplied
ValheimCuisine 2.3.2 / VNEI 0.17.6 DLLs are the reviewed contracts. The resolver
also reads their profile's Jotunn/JsonDotNET dependencies when needed.

```powershell
dotnet run --project tests/DataForge.DomainChecks -c Debug -- bin/Debug/DataForge.dll $managed $core $cuisineDll $vneiDll
# Use '-' when no AzuCraftyBoxes DLL is supplied in the fourth position.
& tests/DataForge.TranspilerChecks/bin/Debug/net48/DataForge.TranspilerChecks.exe bin/Debug/DataForge.dll $managed $core - $vneiDll
```

These checks exercise the production UI reflection adapter against the original
VNEI DLL, managed conversion graphs (amounts, incomplete backlinks, missing
recipes and unindexed facilities), history object resolution, and Cuisine's
accepted-payload lifecycle including shutdown's ServerSync restore event. Plain
VNEI Item data is allocated without its Unity-dependent constructor; no Unity
objects are faked. The net48 runner installs the production history prefix on a
managed method with the original VNEI Item parameter and verifies replacement
and unpatching. These are not game, UI-rendering or multiplayer tests.

Runtime checklist (not yet executed by the automated checks):

1. On a dedicated server and remote client, use the same Debug DataForge DLL.
   Set `fermenter` to convert `MeadBaseEitrMountain_TW` into `MeadEitrMountain_TW`
   x6, and `piece_oven` to convert `UncookedBerryCakePlains_TW` into
   `BerryCakePlains_TW` in 60 seconds. Test both config arrival orders, unchanged
   YAML, repeated Cuisine reloads, and lower/upper-case piece names.
2. Check the final prefab lists, existing facilities and newly built facilities.
   Test E/direct item input and another peer owning the facility. Input must be
   consumed once, output must match, and fermentation progress, oven contents,
   fuel, health and save/reconnect state must survive the reapply.
3. Test omitted conversions, explicit `[]`, override off, and multiple entries
   (valid then invalid, valid then empty). Each entry still replaces its entire
   conversion list; Cuisine recovery does not merge lists or recapture baselines.
   Test an invalid first remote payload and disconnect/reconnect into another world.
4. Open VNEI before and after reload, including a second/inactive selection UI.
   Preserve search/filter/favorite settings, pages, selected station, recipe view,
   scroll, recent items and back/forward history. Remove the currently viewed item;
   it must return to search without stale controls. VNEI does not index cooking
   time: verify 60 seconds in the facility; verify fermentation x6 in its recipe.
5. Repeat without either optional mod. If an optional API layout differs, retain
   the old VNEI index and report the unsupported contract. Simulate index/known/UI
   subscriber errors: do not report partial conversion indexes as success or roll
   back a validated index just because UI rebinding failed. UI/known-state recovery
   gets one bounded retry; it does not start another index or poll each frame.

Index rollback restores DataForge's captured collections/fields and rebinds the
known views. It cannot undo arbitrary effects of external IndexFinished subscribers.
VNEI's own Item/localization-event lifetime is unchanged by this patch; repeated
indexing memory behavior requires separate measurement/review.

## Fireplace managed checks

The net48 runner also checks fireplace capacity multipliers, restoring different baselines,
preserving excess fuel on decrements, and refund calculations. A managed Harmony
fixture checks the fuel guard when installed before/after an existing prefix,
including a previously executed prefix and unpatching. With an optional fourth
argument pointing at AzuCraftyBoxes 1.8.27, it reads that DLL's original IL with
Cecil, applies the production quantity transpiler and verifies only the two
quantity calls change, branch labels and stack signatures stay intact, and an
unsupported layout is rejected. This is not actual Azu/Unity interaction or patch
installation: net48 cannot load the original Fireplace's default-interface
method signature. Game patch installation still needs the checks below.

## Fireplace capacity runtime checklist

Use a disposable world and the same DataForge DLL/config on client, host and
dedicated server. Repeat with AzuCraftyBoxes 1.8.27 installed and absent.

1. Set `2 - Gameplay` / `Fireplace Fuel Multiplier` to 10. Place a wood torch and a
   hearth; they must show maxima of 40 and 200, with original starting fuel and
   burn speed. A mod fireplace with an original capacity of 200 must show 2000.
   Change the multiplier repeatedly; each result must use the original baseline.
   Infinite fires, non-refillable candles, smelters and cooking stations are excluded.
2. Test one-at-a-time and fill-all refuelling from inventory and permitted nearby
   containers. Counts must decrease by fuel actually accepted. Keep Azu's range,
   allow/deny lists and container permissions in force. Inspect the DataForge log
   for successful guard installation, and repeat while another player refuels.
3. Store 80 fuel in a hearth, lower the multiplier to 2, then set 1. Existing fuel must remain,
   ticking down normally. Each fireplace must recover its own original capacity
   at 1; fill-all must not add items back to inventory or consume fuel above the
   limit. Exercise negative AddFuelAmount RPCs and owner changes as well.
4. Destroy/refund a fireplace with stored excess: the owner should return whole
   fuel units excluding its original starting fuel, once only. Destruction with
   blocked drops must return none. Save/reconnect and verify counts again.
5. Change the locked server setting and reconnect clients, unload/reload zones,
   switch worlds, and quit. Check instance baselines are cleared and no destroyed
   objects remain registered. Old `maxStoredFuel` and `Fireplace Fuel Capacity`
   values must not configure or migrate into the new key; set custom values explicitly.

These gameplay, network and native Unity lifecycle checks have not been replaced
by the managed checks.

`DomainChecks` runs the merged YAML converter and plain managed game data on .NET 8.
It checks compact regular tuples and reserved Upgrader entries, hidden metadata preservation,
whole-recipe reference projection/serialization/copy-back (including zero/one amounts,
Upgrader classification, exact quality, upgradeability and empty lists), and invalid
input rejection. The runtime caller supplies the recipe's upgradeability so the
actual reference builder can run without a simulated ObjectDB. It also exercises damage
value updates, item/effect field round trips, removed-schema checks, source-free
conversion YAML. Effect-list checks cover original
game metadata copying without shared mutable entries, omission, and explicit clearing.
It constructs
the codec without manager initialization: the installed Harmony needs the net48
runner while the merged YAML library needs default-interface-method support.
Prefab lookup, baseline capture from Unity objects, live reload and gameplay are
not exercised by this process.

## Recipe reference runtime checklist

1. Restart with the rebuilt DLL and run `dataforge:refer recipe` after the world
   loads. In `recipes.reference.yml`, confirm SwordNiedhoggBlood retains
   `upgrade: Upgrader6Weapon` and ordinary resources with amount 1 stay at 1.
   Repeat on the dedicated server with the same loaded content.
2. In a disposable world, copy the regenerated entry into `recipes.yml` and enable
   the override. Check ordinary crafting and Upgrader requirements/consumption,
   then reload/remove the override and confirm the baseline is restored.

Reference regeneration does not rewrite `recipes.yml` or `recipes_*.yml`. Any
incorrect zeros or ordinary idol entries copied from an older reference need
manual comparison with the regenerated reference; intentional zeros remain valid.
These game/server steps are not covered by the managed checks.

## Effect-list metadata runtime checklist

1. Restart with the rebuilt DLL. Apply Burning with the original three
   `startEffects` names copied from `effects.full.yml`. Let any existing Burning
   expire and trigger it again. Check movement tracking, size, variant-selected
   fire colour and cleanup when the effect ends. Repeat with Wet, Freezing and Poison.
2. Reorder or select a subset of the original list, and use a test effect with
   repeated prefab names carrying different variants or child transforms. Each
   enabled occurrence must keep its own metadata; disabled occurrences must not
   displace enabled ones. Check both start and stop lists independently.
3. Repeat with `cloneFrom`, reload/remove overrides, and reconnect. Omission must
   preserve the current list; `None` and `''` must clear it. An unknown prefab
   anywhere in the list must leave that entire slot unchanged. A newly added
   prefab must retain the previous default behaviour, without forced attachment.

This checklist requires Unity/game execution. The desktop checks do not validate
prefab-name matching, native object lifetime, visual results or multiplayer behaviour.

## Deep North field support runtime checklist

Use the same rebuilt DataForge DLL on client/host/dedicated roles. This is a manual
checklist, not a record of successful gameplay tests.

1. Regenerate item/effect references and full scaffolds. Inspect StaffOrbofAhri,
   StaffThunderBlood, StaffSpiritCaller and Staff_FrostOrbs. Confirm attack-graph
   comments are absent, owner section headers remain, and editable fields are
   preserved. Copy an entry to an override file and reload it without schema errors.
2. Override only Frost Kiln health, then reload and remove the override. Confirm
   `None: FrozenFuel` survives, existing fuel/queues remain, and Ice produces the
   same number of Liquid Frost items. Repeat with ordinary ore smelters.
3. Inspect upgrade-only staff recipes. Confirm ordinary inputs and
   `upgrade: Upgrader7Weapon` appear together under `resources`. Edit, empty and
   omit the list; reload/remove overrides. Check ordinary and upgrader
   material validation/consumption agree, including qualityBonus, full inventory
   and failed upgrades. Save/reconnect and check item counts.
4. Change ice equipment flags; verify omission/false, live inventory refresh and
   restore. Existing projectiles and linked shared-prefab damage must remain unchanged.
5. Reapply Staff_FrostOrbs after changing react values and test the next effect's
   minimum spawn threshold and level-scaled damage. Already active effects must
   retain their state. Check removal and baseline restoration.

The pattern-rejection logging path requires the game's ThreadingHelper singleton. Exercise altered patterns/other transpilers in-game; the standalone runner deliberately does not initialize a fake BepInEx/Unity process. Static checks do not prove Harmony patch installation, per-frame performance, native Unity calls, UI appearance or network behavior.

## Valheim 1.0.7 runtime checklist

1. Restart the game after Debug deployment. Confirm DataForge initializes without `ZRoutedRpc.Everybody`, ambiguous Harmony target or missing-signature errors. Existing processes retain the previously loaded DLL.
2. In a disposable world, open the new build menu with mouse and controller: confirm DataForge does not add a top-level piece list, and check configured entries through the existing Categories list. Move a same-name mod category such as `Furniture: GB_Parchment_Tool`; its pieces must remain in the one existing Furniture category after repeated PieceManager refreshes, and `hammerLayout.reference.yml` must still describe the pre-DataForge source table and category. Verify category order/custom labels, search, favorites, simple tools, comfort badges and both hover highlights. Change language and configuration while open; close/reopen, switch tools and reconnect. Pooled buttons must not retain another piece's badge/highlight.
3. Craft one item and batches with integer/fractional acquisition multipliers, full inventories, partial stacks and quality/world-level differences. Check capacity and output use one reservation, ingredients are consumed once, upgrades and all three upgrader outcomes remain vanilla, and cheated state is carried through. Take several cooked items and verify slot removal, output count and cheated state.
4. Test client/host and dedicated server, Steam and crossplay: initial/reconnect sync, non-admin changes to locked settings, icon source authority, large/fragmented payloads, duplicate/late messages and disconnect cleanup. Check item/piece/status/recipe clone restoration and API notifications through a second world.
5. Repeat with the optional mods actually in use (MagicPlugin, VNEI, VeiledRecipes, Jotunn/PieceManager). Other mods' old-game binaries are not fixed by DataForge's bundled ServerSync patch. Check Harmony ordering and no duplication after repeated menu/world lifecycles.

The packaging manifest requires BepInExPack Valheim 5.4.2351 as specified by the global workflow; changing that manifest does not replace an installed BepInEx runtime.

## Source ownership policy checks (2026-09-10)

Reference-section ownership now retains plugin GUIDs internally, rejects ambiguous embedded-resource owners and partial-token guesses, and detects same-name bundle reloads using bundle instance identity plus resource readiness. Different GUIDs with the same display name no longer suppress an asset-name collision. The existing reference YAML section naming and public clone API format are unchanged; more uncertain entries can appear under Unknown / Untracked.

`AssetOwnerMatching.cs` is identically vendored in ServeYouRight and DataForge so the independently installed mods need no shared runtime DLL. Keep both copies and the collision tests synchronized when changing this policy. LogicChecks includes eight ownership assertions in one additional test case. DataForge's reference-generation catalog retains its own lifecycle; ServeYouRight's gameplay filter and clone bridge are separate consumers with different policies.
