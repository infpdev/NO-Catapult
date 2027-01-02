// ============================================================================
// WirePullBack.cs
// Pulls a landed aircraft back along the carrier deck after it catches an
// arrestor wire, returning it toward the wire's rest center.
//
// Notes:
//   - Prefix on ArrestorGear.Unhook. Returning false keeps the wire attached
//     while the pull is running; returning true lets the game unhook it.
//   - Only starts once horizontal speed relative to the deck is 3 m/s or less.
//     If the hook has no parent aircraft, the wire is released immediately.
//   - Pulls back until 70% of the initial stretch remains, speeding up with
//     PullAccel and slowing in time to stop at the target. Timeout is a safety
//     release.
//   - Pressing Brake after the pull starts cancels it. Brake already held when
//     the pull starts does not cancel until it is released and pressed again.
//   - Velocity change is applied to the cockpit, the hook part and every
//     attached part. Progress is logged every 0.5 s.
//
// Check these if a game update breaks something:
//   ArrestorGear: Unhook, private fields "attachedHook" (TailHook) and
//                 "restCenter" (Transform), wireNumber
//   TailHook: unitPart, hookEnd
//   UnitPart: parentUnit, rb, IsDetached()
//   Aircraft: hit.collider, partLookup, CockpitRB()
//   Rigidbody: linearVelocity, AddForce, GetPointVelocity
//   GameManager: IsLocalAircraft()
//   Rewired: ReInput.players.GetPlayer(0).GetButton("Brake")
//   Ours: Dbg.LogInfo
// ============================================================================

using System.Collections.Generic;
using Catapult;
using HarmonyLib;
using Rewired;
using UnityEngine;

[HarmonyPatch(typeof(ArrestorGear), nameof(ArrestorGear.Unhook))]
public static class WirePullback
{
    // --- Limits --------------------------------------------------------------
    private const float PullAccel = 3f; // m/s²
    private const float PullSpeed = 4f; // m/s backwards
    private const float PullBackFraction = 0.7f;
    private const float Timeout = 10f; // s, safety release

    // --- State ---------------------------------------------------------------
    private static readonly Dictionary<ArrestorGear, (float time, float stretch)> started = [];
    private static readonly HashSet<ArrestorGear> brakeArmed = [];
    private static float nextLog;

    // --- Game fields ---------------------------------------------------------
    private static readonly AccessTools.FieldRef<ArrestorGear, TailHook> attachedHook =
        AccessTools.FieldRefAccess<ArrestorGear, TailHook>("attachedHook");
    private static readonly AccessTools.FieldRef<ArrestorGear, Transform> restCenter =
        AccessTools.FieldRefAccess<ArrestorGear, Transform>("restCenter");

    // --- Pullback ------------------------------------------------------------
    // Returning false keeps the wire attached
    static bool Prefix(ArrestorGear __instance)
    {
        TailHook hook = attachedHook(__instance);
        var aircraft = hook != null ? hook.unitPart.parentUnit as Aircraft : null;
        if (aircraft == null)
        {
            started.Remove(__instance);
            Dbg.LogInfo($"[WirePullback] wire {__instance.wireNumber}: no aircraft, releasing");
            return true;
        }

        Rigidbody deck = aircraft.hit.collider?.attachedRigidbody;
        Vector3 deckVelocity =
            deck != null ? deck.GetPointVelocity(hook.hookEnd.position) : Vector3.zero;
        Vector3 velocity = hook.unitPart.rb.linearVelocity - deckVelocity;
        Vector3 back = Vector3.ProjectOnPlane(
            restCenter(__instance).position - hook.hookEnd.position,
            Vector3.up
        );
        float stretch = back.magnitude;
        back.Normalize();

        if (!started.TryGetValue(__instance, out var begin))
        {
            // Only pull back if the plane has actually stopped
            if (velocity.magnitude > 3f)
            {
                Dbg.LogInfo($"[WirePullback] not stopped ({velocity.magnitude:F1} m/s), releasing");
                return true;
            }
            started[__instance] = begin = (Time.fixedTime, stretch);
            brakeArmed.Remove(__instance);
            nextLog = 0f;
            Dbg.LogInfo($"[WirePullback] START, stretch={stretch:F1} m");
        }

        float elapsed = Time.fixedTime - begin.time;
        float backSpeed = Vector3.Dot(velocity, back);
        float remaining = Mathf.Max(stretch - begin.stretch * (1f - PullBackFraction), 0f);

        // Brake cancels the pull, but only on a press made after it started
        if (GameManager.IsLocalAircraft(aircraft))
        {
            bool braking = ReInput.players.GetPlayer(0).GetButton("Brake");
            if (!braking)
                brakeArmed.Add(__instance);
            else if (brakeArmed.Contains(__instance))
            {
                started.Remove(__instance);
                Dbg.LogInfo($"[WirePullback] cancelled by brake, t={elapsed:F1} s");
                return true;
            }
        }

        if ((remaining < 0.5f && Mathf.Abs(backSpeed) < 0.5f) || elapsed >= Timeout)
        {
            started.Remove(__instance);
            Dbg.LogInfo($"[WirePullback] END, t={elapsed:F1} s, stretch={stretch:F1} m");
            return true;
        }

        // Speed up gently, then slow down in time to stop at the target
        float target = Mathf.Min(
            PullSpeed,
            elapsed * PullAccel,
            Mathf.Sqrt(2f * PullAccel * remaining)
        );
        Vector3 change = back * Mathf.Clamp(target - backSpeed, -0.5f, 0.5f);

        var bodies = new HashSet<Rigidbody> { aircraft.CockpitRB(), hook.unitPart.rb };
        foreach (UnitPart part in aircraft.partLookup)
        {
            if (part != null && !part.IsDetached() && part.rb != null)
                bodies.Add(part.rb);
        }
        foreach (Rigidbody body in bodies)
            body.AddForce(change, ForceMode.VelocityChange);

        if (Time.fixedTime >= nextLog)
        {
            nextLog = Time.fixedTime + 0.5f;
            Dbg.LogInfo(
                $"[WirePullback] t={elapsed:F1} s, backSpeed={backSpeed:F1}, "
                    + $"target={target:F1}, remaining={remaining:F1} m"
            );
        }

        return false;
    }
}
