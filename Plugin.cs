using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Behaviour.Unit;
using Source.Galaxy;
using Source.Galaxy.POI;
using Source.Spacestation;
using Source.Galaxy.POI.Station;

namespace AbsolutionDronebayEdition
{
    [BepInPlugin("openai.absolution.dronebay.edition", "Absolution Dronebay Edition", "1.5.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string NewShipId = "Absolution Dronebay Edition";
        internal const string NewShipName = "Absolution Dronebay Edition";
        private static Plugin Instance;
        private Harmony harmony;
        private readonly Dictionary<UnityEngine.Behaviour, bool> persistentShipTooltipStates = new Dictionary<UnityEngine.Behaviour, bool>();
        private readonly Dictionary<Renderer, bool> persistentShipRendererStates = new Dictionary<Renderer, bool>();
        private GameObject trackedPersistentShip;

        private void Awake()
        {
            Instance = this;
            harmony = new Harmony("openai.absolution.dronebay.edition");
            harmony.PatchAll(typeof(Plugin).Assembly);
            PatchStorytellerAvailability();
            PatchShipyardRegistryGuard();
            PatchBlueprintShopEligibility();
            PatchHardpointTooltipSourceFix();
            Logger.LogInfo("[ABD-EDITION] Runtime fix 1.5.0 loaded. Blueprint drops and Trading Guild stock enabled; v1.4.2 tooltip and visibility fixes retained.");
            InstallTooltipDiagnostics();
            SceneManager.sceneLoaded += OnSceneLoaded;
            LogSceneState("plugin Awake");
        }


        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApplyMainMenuVisibility(scene);
            LogSceneState("sceneLoaded");
        }

        // The registry object is deliberately persistent so the game can use it as a
        // ship definition. Hide only that persistent source object's renderers in the
        // Main Menu; do not deactivate it or touch scene-created UI/gameplay clones.
        private void ApplyMainMenuVisibility(Scene loadedScene)
        {
            try
            {
                var ships = SpaceShip.GetAll();
                SpaceShip custom = null;
                if (ships == null || !ships.TryGetValue(NewShipId, out custom) || custom == null)
                {
                    Logger.LogInfo("[ABD-EDITION][MENU-VISIBILITY] Custom ship not registered yet; no visibility change.");
                    return;
                }

                GameObject root = custom.gameObject;
                if (root.scene.name != "DontDestroyOnLoad")
                {
                    Logger.LogInfo("[ABD-EDITION][MENU-VISIBILITY] Skipped non-persistent custom ship instance; scene='" + root.scene.name + "'.");
                    return;
                }

                if (trackedPersistentShip != root)
                {
                    persistentShipRendererStates.Clear();
                    persistentShipTooltipStates.Clear();
                    trackedPersistentShip = root;
                }

                Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer renderer = renderers[i];
                    if (renderer == null) continue;
                    if (!persistentShipRendererStates.ContainsKey(renderer))
                        persistentShipRendererStates.Add(renderer, renderer.enabled);
                }

                // Keep the ship-level tooltip available in normal game scenes, but
                // suppress it while the persistent source ship is hidden in Main Menu.
                // Hardpoint generic sources remain disabled by the separate Awake patch;
                // their ItemTooltipSource components stay enabled.
                var genericTooltipType = AccessTools.TypeByName("Behaviour.UI.Tooltip.TooltipSource");
                if (genericTooltipType != null)
                {
                    Component[] tooltipComponents = root.GetComponents(genericTooltipType);
                    for (int i = 0; i < tooltipComponents.Length; i++)
                    {
                        var behaviour = tooltipComponents[i] as UnityEngine.Behaviour;
                        if (behaviour != null && !persistentShipTooltipStates.ContainsKey(behaviour))
                            persistentShipTooltipStates.Add(behaviour, behaviour.enabled);
                    }
                }

                Scene activeScene = SceneManager.GetActiveScene();
                bool hide = activeScene.name == "Main Menu";
                foreach (var pair in persistentShipTooltipStates)
                {
                    var tooltipSource = pair.Key;
                    if (tooltipSource == null) continue;
                    tooltipSource.enabled = hide ? false : pair.Value;
                }
                int changed = 0;
                foreach (var pair in persistentShipRendererStates)
                {
                    Renderer renderer = pair.Key;
                    if (renderer == null) continue;
                    bool desired = hide ? false : pair.Value;
                    if (renderer.enabled != desired)
                    {
                        renderer.enabled = desired;
                        changed++;
                    }
                }

                Logger.LogInfo("[ABD-EDITION][MENU-VISIBILITY] loadedScene='" + loadedScene.name +
                    "'; activeScene='" + activeScene.name + "'; persistentRoot='" + root.name + "'; rendererCount=" + persistentShipRendererStates.Count +
                    "; hidden=" + hide + "; changed=" + changed + ".");
            }
            catch (Exception ex)
            {
                Logger.LogError("[ABD-EDITION][MENU-VISIBILITY] Failed: " + ex);
            }
        }

        private void LogSceneState(string reason)
        {
            try
            {
                Scene active = SceneManager.GetActiveScene();
                var ships = SpaceShip.GetAll();
                SpaceShip custom = null;
                if (ships != null) ships.TryGetValue(NewShipId, out custom);

                Logger.LogInfo("[ABD-EDITION][SCENE] " + reason +
                    "; activeScene='" + active.name + "'" +
                    "; scenePath='" + active.path + "'" +
                    "; buildIndex=" + active.buildIndex +
                    "; loadedSceneCount=" + SceneManager.sceneCount +
                    "; customShipRegistered=" + (custom != null) +
                    "; customShipActive=" + (custom == null ? "n/a" : custom.gameObject.activeInHierarchy) +
                    "; customShipScene='" + (custom == null ? "<none>" : custom.gameObject.scene.name) + "'.");
            }
            catch (Exception ex)
            {
                Logger.LogWarning("[ABD-EDITION][SCENE] Diagnostic failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void PatchBlueprintShopEligibility()
        {
            try
            {
                var method = AccessTools.Method(typeof(ShipBlueprintCostCalculator), "GetEligibleShips", new[] { typeof(int) });
                var postfix = typeof(Plugin).GetMethod(nameof(BlueprintShopEligibilityPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null) throw new MissingMethodException(typeof(ShipBlueprintCostCalculator).FullName, "GetEligibleShips(int)");
                harmony.Patch(method, postfix: new HarmonyMethod(postfix));
                Logger.LogInfo("[ABD-EDITION][BLUEPRINT] Trading Guild eligibility patch installed; normal spawn flag preserved.");
            }
            catch (Exception ex)
            {
                Logger.LogError("[ABD-EDITION][BLUEPRINT] Shop eligibility patch failed: " + ex);
            }
        }

        // Vanilla excludes noRandomSpawn ships from Trading Guild blueprint stock. The
        // custom ship intentionally retains Absolution's noRandomSpawn setting, so add
        // only this registered ship to the eligible list when all other vanilla checks pass.
        private static void BlueprintShopEligibilityPostfix(int level, ref IEnumerable<SpaceShip> __result)
        {
            try
            {
                var ships = SpaceShip.GetAll();
                SpaceShip custom;
                if (ships == null || !ships.TryGetValue(NewShipId, out custom) || custom == null) return;
                if (custom.mint || !ShipBlueprintCostCalculator.CanHaveBlueprint(custom)) return;
                var shipType = custom.shipRoleType.GetShipType();
                if (!ShipBlueprintCostCalculator.IsSizeSupported(shipType) ||
                    ShipBlueprintCostCalculator.GetUnlockLevel(shipType) > level) return;

                var eligible = __result == null ? new List<SpaceShip>() : __result.ToList();
                if (!eligible.Contains(custom)) eligible.Add(custom);
                __result = eligible;
            }
            catch (Exception ex)
            {
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogError("[ABD-EDITION][BLUEPRINT] Could not add custom ship to Trading Guild blueprint eligibility: " + ex);
            }
        }

        private void PatchShipyardRegistryGuard()
        {
            try
            {
                var method = AccessTools.Method(typeof(Shipyard), "ComputeOfferedShips", new[] { typeof(SpaceStation) });
                var prefix = typeof(Plugin).GetMethod(nameof(ShipyardRegistryGuardPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null) throw new MissingMethodException(typeof(Shipyard).FullName, "ComputeOfferedShips(SpaceStation)");
                harmony.Patch(method, prefix: new HarmonyMethod(prefix));
                Logger.LogInfo("[ABD-EDITION] Shipyard registry guard installed.");
            }
            catch (Exception ex) { Logger.LogError("[ABD-EDITION] Shipyard registry guard failed: " + ex); }
        }

        // ComputeOfferedShips eventually reads UnityEngine.Object.name for each eligible ship.
        // A destroyed Unity object can remain as a non-null CLR reference in the dictionary;
        // Unity's overloaded equality operator identifies that stale reference as null.
        private static void ShipyardRegistryGuardPrefix()
        {
            try
            {
                var ships = SpaceShip.GetAll();
                if (ships == null) return;
                var staleKeys = new List<string>();
                foreach (var pair in ships)
                {
                    if (pair.Value == null)
                    {
                        staleKeys.Add(pair.Key);
                        BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogWarning(
                            "[ABD-EDITION] Stale Unity ship reference in registry: key='" + pair.Key +
                            "', clrNull=" + ReferenceEquals(pair.Value, null) + ".");
                    }
                }
                for (int i = 0; i < staleKeys.Count; i++) ships.Remove(staleKeys[i]);
                if (staleKeys.Count > 0)
                    BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogWarning(
                        "[ABD-EDITION] Removed " + staleKeys.Count + " stale ship registry entr(y/ies) before shipyard enumeration; remaining=" + ships.Count + ".");
                else
                    BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogInfo(
                        "[ABD-EDITION] Shipyard registry check passed; " + ships.Count + " live ship entries.");
            }
            catch (Exception ex)
            {
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogError("[ABD-EDITION] Shipyard registry check failed: " + ex);
            }
        }

        private void PatchStorytellerAvailability()
        {
            try
            {
                var storytellerType = AccessTools.TypeByName("Source.Simulation.Storyteller");
                var method = storytellerType == null ? null :
                    AccessTools.Method(storytellerType, "ShipIsPlayerAvailable", new[] { typeof(SpaceShip) });
                var postfix = typeof(Plugin).GetMethod(nameof(AvailabilityPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null) { Logger.LogWarning("[ABD-EDITION] Storyteller availability method not found; custom ship may remain hidden by story gating."); return; }
                harmony.Patch(method, postfix: new HarmonyMethod(postfix));
                Logger.LogInfo("[ABD-EDITION] Storyteller availability hook installed.");
            }
            catch (Exception ex) { Logger.LogError("[ABD-EDITION] Availability patch failed: " + ex); }
        }

        private static void AvailabilityPostfix(SpaceShip ss, ref bool __result)
        {
            if (ss != null && GetString(ss, "<identifier>k__BackingField") == NewShipId)
                __result = true;
        }

        [HarmonyPatch(typeof(SpaceShip), "LoadAll")]
        private static class LoadAllPatch
        {
            private static void Postfix()
            {
                try { CreateOrRefreshShip(); }
                catch (Exception ex) { BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogError("Ship creation failed: " + ex); }
            }
        }

        private static void CreateOrRefreshShip()
        {
            var ships = SpaceShip.GetAll();
            if (ships == null || !ships.ContainsKey("Absolution") || !ships.ContainsKey("Redemption"))
                throw new InvalidOperationException("Absolution/Redemption are not both present in the ship registry.");

            if (ships.TryGetValue(NewShipId, out var old) && old != null)
            {
                ships.Remove(NewShipId);
                UnityEngine.Object.Destroy(old.gameObject);
            }

            var absolution = ships["Absolution"];
            var redemption = ships["Redemption"];
            var cloneObject = UnityEngine.Object.Instantiate(redemption.gameObject);
            cloneObject.name = NewShipName;
            var clone = cloneObject.GetComponent<SpaceShip>();
            if (clone == null) throw new InvalidOperationException("Redemption clone has no SpaceShip component.");

            // Root generic TooltipSource is managed by ApplyMainMenuVisibility:
            // disabled only in Main Menu and restored in normal game scenes.
            // Hardpoint generic sources are still disabled by the targeted Awake postfix.

            // Keep the clone alive across scene transitions; otherwise Unity can destroy it before the shipyard uses the registry entry.
            UnityEngine.Object.DontDestroyOnLoad(cloneObject);

            // Keep Redemption's visual hierarchy and its drone-bay mechanism.
            // Keep the six common Large slots plus its Large DroneBay; remove only HangarBay.
            CopyNonHangarModuleSlots(redemption, clone);

            // Reuse Absolution's three hardpoint definitions, but clone their GameObjects
            // under the new ship so the originals remain untouched.
            CloneHardpoints(absolution, clone);

            // Match Absolution's commercial identity and unlock data without changing Absolution.
            CopyField(absolution, clone, "<shopItemData>k__BackingField");
            CopyField(absolution, clone, "<costMultiplier>k__BackingField");
            CopyField(absolution, clone, "<shipRoleType>k__BackingField");
            CopyField(absolution, clone, "<maxOfficers>k__BackingField");
            CopyField(absolution, clone, "<hasCommander>k__BackingField");
            CopyField(absolution, clone, "<noRandomSpawn>k__BackingField");
            // The custom ship has its own blueprint identity and must be eligible for pieces.
            // Keep noRandomSpawn copied from Absolution to preserve normal spawn behavior;
            // the targeted shop-eligibility patch below includes this ship without changing that flag.
            SetField(clone, "<noBlueprint>k__BackingField", false);
            CopyField(absolution, clone, "<baseExperienceReward>k__BackingField");
            CopyField(absolution, clone, "<pointValue>k__BackingField");

            SetField(clone, "<identifier>k__BackingField", NewShipId);
            SetField(clone, "<displayName>k__BackingField", NewShipName);
            cloneObject.name = NewShipName;

            ships[NewShipId] = clone;
            if (Instance != null)
                Instance.ApplyMainMenuVisibility(SceneManager.GetActiveScene());
            BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogInfo(
                "[ABD-EDITION] Registered " + NewShipId +
                "; registry count=" + ships.Count +
                "; moduleSlots=" + GetArrayCount(clone, "<moduleSlots>k__BackingField") +
                "; hardpoints=" + GetArrayCount(clone, "<hardpointSlots>k__BackingField") +
                "; model=Redemption; shop data=Absolution.");
        }

        private static void DisableRootGenericTooltipSource(GameObject shipObject)
        {
            if (shipObject == null) return;
            var genericType = AccessTools.TypeByName("Behaviour.UI.Tooltip.TooltipSource");
            if (genericType == null)
            {
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogWarning(
                    "[ABD-EDITION] Root tooltip fix: TooltipSource type not found.");
                return;
            }

            Component[] components = shipObject.GetComponents(genericType);
            int disabled = 0;
            for (int i = 0; i < components.Length; i++)
            {
                var behaviour = components[i] as UnityEngine.Behaviour;
                if (behaviour == null) continue;
                if (behaviour.enabled) behaviour.enabled = false;
                disabled++;
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogInfo(
                    "[ABD-EDITION] Disabled root generic TooltipSource; path='" +
                    GetHierarchyPath(behaviour.transform) + "'; enabled=" +
                    behaviour.enabled + "; active=" + behaviour.gameObject.activeInHierarchy + ".");
            }

            if (disabled == 0)
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogInfo(
                    "[ABD-EDITION] Root tooltip fix: no generic TooltipSource found on custom ship root.");
        }

        private static void CopyNonHangarModuleSlots(SpaceShip source, SpaceShip target)
        {
            var sourceArray = GetFieldValue(source, "<moduleSlots>k__BackingField") as Array;
            if (sourceArray == null) throw new InvalidOperationException("Redemption moduleSlots array missing.");
            var kept = new List<object>();
            Type elementType = sourceArray.GetType().GetElementType();
            foreach (var item in sourceArray)
            {
                if (item == null) continue;
                var slotField = FindField(item.GetType(), "<slot>k__BackingField");
                var slotValue = slotField == null ? null : slotField.GetValue(item);
                string slotName = slotValue == null ? "" : slotValue.ToString();
                if (slotName.IndexOf("HangarBay", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                // SpaceShipModule is a small serializable slot-definition object. Clone it
                // independently so the new ship cannot share mutable slot state with Redemption.
                kept.Add(ClonePlainObject(item));
            }
            var result = Array.CreateInstance(elementType, kept.Count);
            for (int i = 0; i < kept.Count; i++) result.SetValue(kept[i], i);
            SetField(target, "<moduleSlots>k__BackingField", result);

            if (!kept.Any(x => {
                var f = FindField(x.GetType(), "<slot>k__BackingField");
                return f != null && Convert.ToString(f.GetValue(x)).IndexOf("DroneBay", StringComparison.OrdinalIgnoreCase) >= 0;
            }))
                throw new InvalidOperationException("Redemption's Large DroneBay slot was not found; refusing to register an incorrect ship.");
        }

        private static void CloneHardpoints(SpaceShip source, SpaceShip target)
        {
            var sourceArray = GetFieldValue(source, "<hardpointSlots>k__BackingField") as Array;
            if (sourceArray == null || sourceArray.Length != 3)
                throw new InvalidOperationException("Absolution did not expose exactly three hardpoints.");
            Type elementType = sourceArray.GetType().GetElementType();
            var result = Array.CreateInstance(elementType, sourceArray.Length);
            for (int i = 0; i < sourceArray.Length; i++)
            {
                var component = sourceArray.GetValue(i) as Component;
                if (component == null) throw new InvalidOperationException("Absolution hardpoint " + i + " is null.");
                var child = UnityEngine.Object.Instantiate(component.gameObject, target.transform);
                child.name = component.gameObject.name;
                var clonedComponent = child.GetComponent(elementType);
                if (clonedComponent == null)
                    throw new InvalidOperationException("Cloned hardpoint " + i + " has no SpaceShipHardpoint component.");

                // Do not overwrite tooltip fields here. SpaceShipHardpoint.Awake()
                // obtains its local ItemTooltipSource with GetComponent<>() and creates
                // its own empty TooltipSource with AddComponent<TooltipSource>().
                // Rebinding both fields to ItemTooltipSource (as v0.8 did) is invalid:
                // emptyTooltip is a TooltipSource, not an ItemTooltipSource.
                var itemTooltipType = AccessTools.TypeByName("Behaviour.UI.Tooltip.ItemTooltipSource");
                var emptyTooltipType = AccessTools.TypeByName("Behaviour.UI.Tooltip.TooltipSource");
                if (itemTooltipType == null || child.GetComponent(itemTooltipType) == null)
                    throw new InvalidOperationException("Cloned hardpoint " + i + " has no local ItemTooltipSource component.");
                if (emptyTooltipType == null || FindField(clonedComponent.GetType(), "emptyTooltip") == null)
                    throw new InvalidOperationException("TooltipSource type or emptyTooltip field was not found.");

                var localItemTooltip = child.GetComponent(itemTooltipType);
                var localEmptyTooltip = GetFieldValue(clonedComponent, "emptyTooltip");
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogInfo(
                    "[ABD-EDITION] Hardpoint " + i + " Awake tooltip refs: item=" +
                    (localItemTooltip == null ? "null" : localItemTooltip.GetType().FullName) +
                    "; empty=" + (localEmptyTooltip == null ? "null" : localEmptyTooltip.GetType().FullName) + ".");

                // The runtime-created clone may bypass the usual prefab index setup, so assign its array index.
                SetField(clonedComponent, "<index>k__BackingField", i);

                // The requested edition has three Large hardpoints. Absolution's third
                // prefab hardpoint is Medium, so promote it and give it a Large-compatible
                // default builder copied from the first Large hardpoint.
                var currentSize = GetFieldValue(clonedComponent, "size");
                if (currentSize == null || !currentSize.GetType().IsEnum)
                    throw new InvalidOperationException("Could not determine the hardpoint size enum from the cloned component.");
                SetField(clonedComponent, "size", Enum.Parse(currentSize.GetType(), "Large"));
                if (i == 2)
                {
                    var firstLarge = result.GetValue(0) as Component;
                    if (firstLarge != null)
                    {
                        var largeDefault = GetFieldValue(firstLarge, "defaultEquipment");
                        if (largeDefault != null) SetField(clonedComponent, "defaultEquipment", largeDefault);
                    }
                }
                result.SetValue(clonedComponent, i);
            }
            SetField(target, "<hardpointSlots>k__BackingField", result);
        }


        [HarmonyPatch]
        private static class HardpointSetItemDiagnostics
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(AccessTools.TypeByName("Behaviour.Unit.SpaceShipHardpoint"), "SetItem");
            }

            private static void Postfix(object __0, object __instance)
            {
                try
                {
                    var hardpoint = __instance as Component;
                    if (hardpoint == null) return;

                    var tooltipField = FindField(hardpoint.GetType(), "tooltip");
                    var tooltip = tooltipField == null ? null : tooltipField.GetValue(hardpoint);
                    var tooltipItem = ReadMember(tooltip, "item");
                    var ship = hardpoint.GetComponentInParent<SpaceShip>();
                    var shipId = ship == null ? "<no SpaceShip parent>" :
                        Convert.ToString(ReadMember(ship, "<identifier>k__BackingField"));

                    var log = BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION");
                    log.LogInfo("[ABD-EDITION] HP-SET" +
                        " ship='" + shipId + "'" +
                        " path='" + GetHierarchyPath(hardpoint.transform) + "'" +
                        " index='" + Convert.ToString(ReadMember(hardpoint, "<index>k__BackingField")) + "'" +
                        " arg=" + DescribeUnityObject(__0) +
                        " tooltip=" + DescribeUnityObject(tooltip) +
                        " tooltip.item=" + DescribeUnityObject(tooltipItem) + ".");
                }
                catch (Exception ex)
                {
                    BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogWarning(
                        "[ABD-EDITION] HP-SET diagnostic failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }


        // v1.2: SpaceShipHardpoint.Awake creates an additional generic TooltipSource.
        // Disable only that generic source on this custom ship, retaining ItemTooltipSource.
        // The postfix runs for runtime and UI-scene clones, so the fix follows recreated hardpoints.
        private void PatchHardpointTooltipSourceFix()
        {
            try
            {
                var hardpointType = AccessTools.TypeByName("Behaviour.Unit.SpaceShipHardpoint");
                var awake = hardpointType == null ? null : AccessTools.Method(hardpointType, "Awake");
                var postfix = typeof(Plugin).GetMethod(
                    nameof(HardpointAwakeTooltipFixPostfix),
                    BindingFlags.Static | BindingFlags.NonPublic);

                if (awake == null || postfix == null)
                    throw new MissingMethodException("Could not resolve SpaceShipHardpoint.Awake or its tooltip-fix postfix.");

                harmony.Patch(awake, postfix: new HarmonyMethod(postfix));
                Logger.LogInfo("[ABD-EDITION] Hardpoint tooltip-source fix installed.");
            }
            catch (Exception ex)
            {
                Logger.LogError("[ABD-EDITION] Hardpoint tooltip-source fix failed: " + ex);
            }
        }

        private static void HardpointAwakeTooltipFixPostfix(Component __instance)
        {
            try
            {
                if (__instance == null) return;

                Transform current = __instance.transform;
                bool isOurShip = false;
                while (current != null)
                {
                    if (string.Equals(current.name, NewShipName, StringComparison.OrdinalIgnoreCase) ||
                        current.name.StartsWith(NewShipName + "(", StringComparison.OrdinalIgnoreCase))
                    {
                        isOurShip = true;
                        break;
                    }
                    current = current.parent;
                }
                if (!isOurShip) return;

                var genericSource = GetFieldValue(__instance, "emptyTooltip") as UnityEngine.Behaviour;
                if (genericSource != null && genericSource.enabled)
                {
                    genericSource.enabled = false;
                    BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogInfo(
                        "[ABD-EDITION] Disabled generic TooltipSource on custom hardpoint '" +
                        __instance.name + "'; ItemTooltipSource left enabled. Path='" +
                        GetHierarchyPath(__instance.transform) + "'.");
                }
            }
            catch (Exception ex)
            {
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogWarning(
                    "[ABD-EDITION] Hardpoint tooltip-source fix skipped: " +
                    ex.GetType().Name + ": " + ex.Message);
            }
        }

        // v1.1 diagnostic-only hooks. These observe the existing tooltip pipeline;
        // they do not change tooltip behavior, ship registration, slots, or prefabs.
        private void InstallTooltipDiagnostics()
        {
            var sourceType = AccessTools.TypeByName("Behaviour.UI.Tooltip.TooltipSource");
            var uiTooltipType = AccessTools.TypeByName("UITooltip");
            var compareTooltipType = AccessTools.TypeByName("CompareTooltip");

            InstallTracePatch(sourceType, "OnPointerEnter", 1, "TooltipSourcePointerEnterPrefix", "TooltipSourcePointerEnterPostfix");
            InstallTracePatch(sourceType, "OnPointerExit", 1, "TooltipSourcePointerExitPrefix", "TooltipSourcePointerExitPostfix");
            InstallTracePatch(sourceType, "OnMouseEnter", 0, "TooltipSourceMouseEnterPrefix", "TooltipSourceMouseEnterPostfix");
            InstallTracePatch(sourceType, "OnMouseExit", 0, "TooltipSourceMouseExitPrefix", "TooltipSourceMouseExitPostfix");
            InstallTracePatch(sourceType, "SetHoveredThroughView", 1, "TooltipSourceViewHoverPrefix", "TooltipSourceViewHoverPostfix");
            InstallTracePatch(uiTooltipType, "Show", 2, "TooltipShowPrefix", "TooltipShowPostfix");
            InstallTracePatch(uiTooltipType, "SetContent", 1, "TooltipSetContentPrefix", "TooltipSetContentPostfix");
            InstallTracePatch(compareTooltipType, "SetContent", 1, "CompareSetContentPrefix", "CompareSetContentPostfix");
        }

        private void InstallTracePatch(Type type, string methodName, int parameterCount, string prefixName, string postfixName)
        {
            try
            {
                if (type == null)
                {
                    Logger.LogWarning("[ABD-EDITION][TIP] Type not found for " + methodName + "; hook skipped.");
                    return;
                }

                var method = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == parameterCount);
                if (method == null)
                {
                    Logger.LogWarning("[ABD-EDITION][TIP] Method not found: " + type.FullName + "." + methodName + "/" + parameterCount);
                    return;
                }

                var prefix = typeof(Plugin).GetMethod(prefixName, BindingFlags.Static | BindingFlags.NonPublic);
                var postfix = typeof(Plugin).GetMethod(postfixName, BindingFlags.Static | BindingFlags.NonPublic);
                harmony.Patch(method,
                    prefix: prefix == null ? null : new HarmonyMethod(prefix),
                    postfix: postfix == null ? null : new HarmonyMethod(postfix));
                Logger.LogInfo("[ABD-EDITION][TIP] Hook installed: " + type.FullName + "." + methodName);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("[ABD-EDITION][TIP] Hook failed for " + methodName + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void TooltipSourcePointerEnterPrefix(object __instance)
        {
            LogTooltipSource("POINTER-ENTER pre", __instance);
        }

        private static void TooltipSourcePointerEnterPostfix(object __instance)
        {
            LogTooltipSource("POINTER-ENTER post", __instance);
        }

        private static void TooltipSourcePointerExitPrefix(object __instance)
        {
            LogTooltipSource("POINTER-EXIT pre", __instance);
        }

        private static void TooltipSourcePointerExitPostfix(object __instance)
        {
            LogTooltipSource("POINTER-EXIT post", __instance);
        }

        private static void TooltipSourceMouseEnterPrefix(object __instance)
        {
            LogTooltipSource("MOUSE-ENTER pre", __instance);
        }

        private static void TooltipSourceMouseEnterPostfix(object __instance)
        {
            LogTooltipSource("MOUSE-ENTER post", __instance);
        }

        private static void TooltipSourceMouseExitPrefix(object __instance)
        {
            LogTooltipSource("MOUSE-EXIT pre", __instance);
        }

        private static void TooltipSourceMouseExitPostfix(object __instance)
        {
            LogTooltipSource("MOUSE-EXIT post", __instance);
        }

        private static void TooltipSourceViewHoverPrefix(object __instance, object[] __args)
        {
            LogTooltipSource("VIEW-HOVER pre hovered=" + (__args != null && __args.Length > 0 ? Convert.ToString(__args[0]) : "?"), __instance);
        }

        private static void TooltipSourceViewHoverPostfix(object __instance, object[] __args)
        {
            LogTooltipSource("VIEW-HOVER post hovered=" + (__args != null && __args.Length > 0 ? Convert.ToString(__args[0]) : "?"), __instance);
        }

        private static void TooltipShowPrefix(object[] __args)
        {
            object source = __args != null && __args.Length > 0 ? __args[0] : null;
            object prefab = __args != null && __args.Length > 1 ? __args[1] : null;
            LogTooltipSource("UITooltip.Show ENTER prefab=" + DescribeUnityObject(prefab), source);
        }

        private static void TooltipShowPostfix(object[] __args)
        {
            object source = __args != null && __args.Length > 0 ? __args[0] : null;
            var enabledField = AccessTools.Field(AccessTools.TypeByName("UITooltip"), "TooltipEnabled");
            object enabled = null;
            try { if (enabledField != null) enabled = enabledField.GetValue(null); } catch { }
            LogTooltipSource("UITooltip.Show EXIT TooltipEnabled=" + Convert.ToString(enabled), source);
        }

        private static void TooltipSetContentPrefix(object __instance, object[] __args)
        {
            object source = __args != null && __args.Length > 0 ? __args[0] : null;
            LogTooltipSource("UITooltip.SetContent ENTER tooltip=" + DescribeUnityObject(__instance), source);
        }

        private static void TooltipSetContentPostfix(object __instance, object[] __args)
        {
            object source = __args != null && __args.Length > 0 ? __args[0] : null;
            LogTooltipSource("UITooltip.SetContent EXIT tooltip=" + DescribeUnityObject(__instance), source);
        }

        private static void CompareSetContentPrefix(object __instance, object[] __args)
        {
            object source = __args != null && __args.Length > 0 ? __args[0] : null;
            object item = ReadMember(source, "item");
            LogTooltipSource("CompareTooltip.SetContent ENTER item=" + DescribeUnityObject(item) +
                " tooltip=" + DescribeUnityObject(__instance), source);
        }

        private static void CompareSetContentPostfix(object __instance, object[] __args)
        {
            object source = __args != null && __args.Length > 0 ? __args[0] : null;
            object item = ReadMember(source, "item");
            LogTooltipSource("CompareTooltip.SetContent EXIT item=" + DescribeUnityObject(item) +
                " tooltip=" + DescribeUnityObject(__instance), source);
        }

        private static void LogTooltipSource(string stage, object value)
        {
            try
            {
                var component = value as Component;
                var item = ReadMember(value, "item");
                var prefab = ReadMember(value, "Prefab");
                var active = component == null ? "n/a" : component.gameObject.activeInHierarchy.ToString();
                var enabled = ReadMember(value, "enabled");
                var path = component == null ? "<not a Component>" : GetHierarchyPath(component.transform);
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogInfo(
                    "[ABD-EDITION][TIP] " + stage +
                    " source=" + DescribeUnityObject(value) +
                    " path='" + path + "'" +
                    " scene='" + (component == null ? "<none>" : component.gameObject.scene.name) + "'" +
                    " active=" + active +
                    " enabled=" + Convert.ToString(enabled) +
                    " item=" + DescribeUnityObject(item) +
                    " prefab=" + DescribeUnityObject(prefab) + ".");
            }
            catch (Exception ex)
            {
                BepInEx.Logging.Logger.CreateLogSource("ABD-EDITION").LogWarning(
                    "[ABD-EDITION][TIP] " + stage + " logging failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static object ReadMember(object instance, string name)
        {
            if (instance == null) return null;
            var field = FindField(instance.GetType(), name);
            if (field != null) return field.GetValue(instance);
            var property = instance.GetType().GetProperty(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return property == null ? null : property.GetValue(instance, null);
        }

        private static string DescribeUnityObject(object value)
        {
            if (value == null) return "null";
            var unityObject = value as UnityEngine.Object;
            if (unityObject != null)
                return "'" + unityObject.name + "'#" + unityObject.GetInstanceID() +
                    "(" + unityObject.GetType().Name + ")";
            return "'" + Convert.ToString(value) + "'(" + value.GetType().Name + ")";
        }

        private static string GetHierarchyPath(Transform transform)
        {
            if (transform == null) return "<null>";
            var names = new List<string>();
            while (transform != null)
            {
                names.Add(transform.name);
                transform = transform.parent;
            }
            names.Reverse();
            return string.Join("/", names.ToArray());
        }

        private static object ClonePlainObject(object source)
        {
            if (source == null) return null;
            var method = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException("System.Object.MemberwiseClone");
            return method.Invoke(source, null);
        }

        private static int GetArrayCount(object instance, string fieldName)
        {
            var value = GetFieldValue(instance, fieldName) as Array;
            return value == null ? -1 : value.Length;
        }

        private static string GetString(object instance, string fieldName)
        {
            return Convert.ToString(GetFieldValue(instance, fieldName));
        }

        private static void CopyField(object from, object to, string fieldName)
        {
            var value = GetFieldValue(from, fieldName);
            if (value == null) throw new InvalidOperationException("Required source field is null: " + fieldName);
            SetField(to, fieldName, value);
        }

        private static object GetFieldValue(object instance, string name)
        {
            var field = FindField(instance.GetType(), name);
            if (field == null) throw new MissingFieldException(instance.GetType().FullName, name);
            return field.GetValue(instance);
        }

        private static void SetField(object instance, string name, object value)
        {
            var field = FindField(instance.GetType(), name);
            if (field == null) throw new MissingFieldException(instance.GetType().FullName, name);
            field.SetValue(instance, value);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            while (type != null)
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field;
                type = type.BaseType;
            }
            return null;
        }
    }
}
