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
    [BepInPlugin("openai.absolution.dronebay.edition", "Absolution Dronebay Edition", "1.5.1")]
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
            Logger.LogInfo("[ABD-EDITION] v1.5.1 loaded.");
            SceneManager.sceneLoaded += OnSceneLoaded;
        }


        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApplyMainMenuVisibility(scene);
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
                    return;
                }

                GameObject root = custom.gameObject;
                if (root.scene.name != "DontDestroyOnLoad")
                {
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

            }
            catch (Exception) { }
        }

        private void PatchBlueprintShopEligibility()
        {
            try
            {
                var method = AccessTools.Method(typeof(ShipBlueprintCostCalculator), "GetEligibleShips", new[] { typeof(int) });
                var postfix = typeof(Plugin).GetMethod(nameof(BlueprintShopEligibilityPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null) throw new MissingMethodException(typeof(ShipBlueprintCostCalculator).FullName, "GetEligibleShips(int)");
                harmony.Patch(method, postfix: new HarmonyMethod(postfix));
            }
            catch (Exception) { }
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
            catch (Exception) { }
        }

        private void PatchShipyardRegistryGuard()
        {
            try
            {
                var method = AccessTools.Method(typeof(Shipyard), "ComputeOfferedShips", new[] { typeof(SpaceStation) });
                var prefix = typeof(Plugin).GetMethod(nameof(ShipyardRegistryGuardPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null) throw new MissingMethodException(typeof(Shipyard).FullName, "ComputeOfferedShips(SpaceStation)");
                harmony.Patch(method, prefix: new HarmonyMethod(prefix));
            }
            catch (Exception) { }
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
                    }
                }
                for (int i = 0; i < staleKeys.Count; i++) ships.Remove(staleKeys[i]);
            }
            catch (Exception) { }
        }

        private void PatchStorytellerAvailability()
        {
            try
            {
                var storytellerType = AccessTools.TypeByName("Source.Simulation.Storyteller");
                var method = storytellerType == null ? null :
                    AccessTools.Method(storytellerType, "ShipIsPlayerAvailable", new[] { typeof(SpaceShip) });
                var postfix = typeof(Plugin).GetMethod(nameof(AvailabilityPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                if (method == null) {  return; }
                harmony.Patch(method, postfix: new HarmonyMethod(postfix));
            }
            catch (Exception) { }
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
                catch (Exception) { }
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
            }
            catch (Exception) { }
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
                }
            }
            catch (Exception) { }
        }

        private static object ClonePlainObject(object source)
        {
            if (source == null) return null;
            var method = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException("System.Object.MemberwiseClone");
            return method.Invoke(source, null);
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
