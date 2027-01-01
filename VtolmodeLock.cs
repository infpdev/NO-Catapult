// ============================================================================
// VtolmodeLock.cs
// Keeps the VTOL and swing-wing systems in Manual mode while parked on a
// carrier and lined up for launch, then restores their previous mode once
// airborne or when the launch is abandoned.
//
// Notes:
//   - Patches SwingWingController.CheckForManualInput,
//     DuctedThrustSystem.ChooseOperatingMode and
//     SwivelDuctSystem.LocalSimFixedUpdate. The prefix returns false to skip
//     the game's method while locked.
//   - Remembers each system's mode before locking and restores it on unlock.
//   - Locks while on the deck (radarAlt <= GroundHeight) and either Ready or
//     Launching. Unlocks when airborne, or if speed drops below 1 (abandoned).
//   - Logs the swivel state once a second.
//
// Check these if a game update breaks something:
//   SwingWingController: CheckForManualInput, aircraft, swingWingMode
//   DuctedThrustSystem: ChooseOperatingMode, aircraft, mode
//   SwivelDuctSystem: LocalSimFixedUpdate, aircraft, swivelDuctMode
//   GameManager: IsLocalAircraft()
//   Aircraft: radarAlt, speed
//   Ours: Catapult.GroundHeight, Catapult.Launching, HudText.Ready, Dbg
// ============================================================================

using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Catapult;

[HarmonyPatch]
public static class VtolModeLock
{
    // --- State ---------------------------------------------------------------
    private static float nextDebug;
    private static bool locked;
    private static readonly Dictionary<object, object> saved = new();

    // --- Patches -------------------------------------------------------------
    [HarmonyPatch(typeof(SwingWingController), nameof(SwingWingController.CheckForManualInput))]
    [HarmonyPrefix]
    static bool SwingPrefix(SwingWingController __instance) =>
        Apply(__instance, __instance.aircraft, ref __instance.swingWingMode);

    [HarmonyPatch(typeof(DuctedThrustSystem), nameof(DuctedThrustSystem.ChooseOperatingMode))]
    [HarmonyPrefix]
    static bool DuctedPrefix(DuctedThrustSystem __instance) =>
        Apply(__instance, __instance.aircraft, ref __instance.mode);

    [HarmonyPatch(typeof(SwivelDuctSystem), nameof(SwivelDuctSystem.LocalSimFixedUpdate))]
    [HarmonyPrefix]
    static void SwivelPrefix(SwivelDuctSystem __instance)
    {
        if (!GameManager.IsLocalAircraft(__instance.aircraft))
            return;

        Apply(__instance, __instance.aircraft, ref __instance.swivelDuctMode);

        if (Time.time >= nextDebug)
        {
            nextDebug = Time.time + 1f;
            Dbg.LogInfo(
                $"[VTOL] swivel running | ready={HudText.Ready} | launching={Catapult.Launching} "
                    + $"| locked={locked} | mode={__instance.swivelDuctMode}"
            );
        }
    }

    // --- Lock logic ----------------------------------------------------------
    // Returns false to skip the game's method while locked
    private static bool Apply<T>(object system, Aircraft aircraft, ref T mode)
        where T : struct, Enum
    {
        if (!GameManager.IsLocalAircraft(aircraft))
            return true;

        UpdateLock(aircraft);

        if (locked)
        {
            if (!saved.ContainsKey(system))
            {
                saved[system] = mode;
                Dbg.LogInfo($"[VTOL] {system.GetType().Name}: {mode} -> Manual");
            }
            mode = (T)Enum.Parse(typeof(T), "Manual");
            return false;
        }

        if (saved.TryGetValue(system, out object previous))
        {
            mode = (T)previous;
            saved.Remove(system);
            string control = mode.ToString() == "Manual" ? "Manual" : "Auto";
            Dbg.LogInfo($"[VTOL] {system.GetType().Name}: restored {control} ({mode})");
        }
        return true;
    }

    private static void UpdateLock(Aircraft aircraft)
    {
        float maxAlt = Catapult.Launching ? Catapult.AirborneHeight : Catapult.GroundHeight;

        locked =
            aircraft.radarAlt <= maxAlt
            && (HudText.Ready || Catapult.Launching || HudText.Finished);
    }
}
