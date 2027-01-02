// ============================================================================
// Catapult.cs
// Runs the carrier catapult launch: holds the aircraft on the deck with the
// brake, accelerates all rigidbodies down the strip, then eases the nose up
// and levels the wings after leaving the deck.
//
// Notes:
//   - Postfix on Aircraft.FixedUpdate updates AlignmentGuide and HudText,
//     then handles Brake input: holding Brake keeps the aircraft on the deck,
//     and releasing it at READY fires the catapult. Pressing it again aborts.
//     Local aircraft only; helicopters are skipped.
//   - Launch starts with gear down, radarAlt <= GroundHeight and
//     HudText.Ready. While launching, radarAlt up to AirborneHeight is allowed.
//   - Accel is sized to reach MaxSpeed by EndMargin, capped at
//     MaxCarrierAccel, and applied to every attached part.
//   - Holding with Brake on the deck matches every body to the deck's
//     velocity and angular velocity.
//   - Prefix on Aircraft.FilterInputs: after leaving the deck, ramps the nose
//     angle toward TargetNosePitchDeg over LevelTime (negative pitch input is
//     nose-up; it never pushes down). Any manual pitch input cancels it.
//   - Wings-level assist runs for LevelTime on top of manual roll input.
//   - Logs on state changes; Active/Hold/Brake repeat every LogInterval.
//
// Check these if a game update breaks something:
//   Aircraft: FixedUpdate, FilterInputs, GetControlsFilter(), hit.collider,
//             gearDeployed, radarAlt, speed, cockpit.xform, CockpitRB(),
//             partLookup, transform, controlInputs
//   HeloControlsFilter
//   TargetCalc: GetAngleOnAxis()
//   UnitPart: IsDetached(), rb
//   Rigidbody: linearVelocity, angularVelocity, AddForce, GetPointVelocity,
//              isKinematic
//   Airbase.Runway: Start, End
//   GameManager: IsLocalAircraft()
//   Rewired: ReInput.players.GetPlayer(0), "Brake" button, "Pitch" axis
//   Ours: AlignmentGuide (Update, TryFindStrip), HudText (Tick, Ready,
//         Complete, Hide), Dbg
// ============================================================================

using System.Collections.Generic;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace Catapult;

[HarmonyPatch]
public static class Catapult
{
    // --- Limits --------------------------------------------------------------
    private const float LogInterval = 0.5f; // s
    private const float MaxSpeed = 300f / 3.6f;
    internal const float GroundHeight = 0.25f;

    private const float EndMargin = 10f; // m, reach target speed this far before the end
    private const float MaxCarrierAccel = 50f; // m/s², about 5 g
    private const float HoldSpeed = 1f; // m/s, below this counts as stopped for holding

    internal const float AirborneHeight = 1f; // m

    private const float RollGain = 0.025f; // how hard it rolls back to level
    private const float RollDamping = 0.25f; // resists roll speed
    private const float LevelTime = 3f; // s after leaving the deck

    private const float TargetNosePitchDeg = 5f; // nose-up attitude target
    private const float OverrideDeadzone = 0.1f; // stick movement that cancels the assist
    private const float NoseUpGain = 0.2f; // stick per degree behind the target

    // --- State ---------------------------------------------------------------
    private static Aircraft currentAircraft;
    private static float nextLogTime;
    private static bool wasBraking;
    private static bool launchDone;

    private static Airbase.Runway lockedRunway;
    private static bool lockedReversed;

    private static readonly HashSet<Rigidbody> bodies = [];
    private static string lastState = "";

    private static float levelUntil;
    private static bool launched;

    private static bool noseUpActive;
    private static bool rollLevelActive;

    private static float noseUpStartTime;
    private static float noseUpStartPitch;

    internal static bool Launching => lockedRunway != null;

    private static bool BrakeHeld => ReInput.players.GetPlayer(0).GetButton("Brake");

    private static bool OnDeck(Aircraft aircraft) =>
        aircraft.hit.collider != null && aircraft.hit.collider.attachedRigidbody != null;

    private static bool TryLockStrip(Aircraft aircraft) =>
        AlignmentGuide.TryFindStrip(aircraft, out lockedRunway, out lockedReversed);

    // --- Launch update -------------------------------------------------------
    [HarmonyPatch(typeof(Aircraft), "FixedUpdate")]
    [HarmonyPostfix]
    static void CatapultPostfix(Aircraft __instance)
    {
        if (!GameManager.IsLocalAircraft(__instance))
            return;

        if (__instance != currentAircraft)
        {
            currentAircraft = __instance;
            lockedRunway = null;
            launched = launchDone = wasBraking = false;
            levelUntil = 0f;
            noseUpActive = false;
        }

        if (__instance.GetControlsFilter() is HeloControlsFilter)
        {
            HudText.Hide();
            return;
        }

        AlignmentGuide.Update(__instance);
        HudText.Tick(__instance);

        float kmh = __instance.speed * 3.6f;

        bool braking = BrakeHeld;
        bool releasedNow = wasBraking && !braking;
        wasBraking = braking;

        if (BrakeHeld && !Launching)
        {
            if (__instance.speed < HoldSpeed)
                launched = false;

            if (!OnDeck(__instance))
            {
                Stop("Brake", "Brake held | Not on a carrier");
                return;
            }

            bool hold =
                __instance.gearDeployed
                && __instance.radarAlt <= GroundHeight
                && __instance.speed < HoldSpeed;

            string checks =
                $"hold={hold} | gear={__instance.gearDeployed} "
                + $"| altOk={__instance.radarAlt <= GroundHeight} (limit {GroundHeight}) "
                + $"| speedOk={__instance.speed < HoldSpeed} (speed {__instance.speed:F2}, limit {HoldSpeed:F2} m/s)";

            string state =
                $"Speed: {kmh:F1} km/h | Alt: {__instance.radarAlt:F2}m | Gear: {__instance.gearDeployed}";

            if (hold)
                Stop("Hold", $"HOLD | {state} | {HoldStill(__instance)}");
            else
                Stop("Brake", $"BRAKE, not holding | {checks}");
            return;
        }

        // Start on brake release at READY, then run until done or aborted
        if (!Launching && !(releasedNow && HudText.Ready))
            return;

        if (!__instance.gearDeployed)
        {
            Stop("Gear", "Gear not deployed");
            return;
        }

        float maxAlt = Launching ? AirborneHeight : GroundHeight;
        if (__instance.radarAlt > maxAlt)
        {
            Stop("High", $"Too high | Alt: {__instance.radarAlt:F2}m");
            return;
        }

        if (__instance.speed >= MaxSpeed)
        {
            HudText.Complete();
            Stop("Speed", $"Launch complete | {kmh:F1} km/h");
            return;
        }

        if (!TryGetCarrierRemaining(__instance, out float remaining))
        {
            Stop("NoDeck", "Not on a carrier strip");
            return;
        }

        CollectBodies(__instance);

        float distance = Mathf.Max(remaining - EndMargin, 5f);
        float speed = __instance.speed;
        float magnitude = Mathf.Min(
            (MaxSpeed * MaxSpeed - speed * speed) / (2f * distance),
            MaxCarrierAccel
        );

        Vector3 accel = __instance.cockpit.xform.forward * magnitude;

        foreach (Rigidbody body in bodies)
            body.AddForce(accel, ForceMode.Acceleration);

        LockYaw(__instance);

        launched = true;

        Log(
            "Active",
            $"ACTIVE | Carrier, {remaining:F0} m left | Accel: {magnitude:F1} | Speed: {kmh:F1} km/h | Bodies: {bodies.Count}"
        );
    }

    // --- Post-launch attitude ------------------------------------------------

    private static void ApplyNoseUp(Aircraft aircraft)
    {
        if (!GameManager.IsLocalAircraft(aircraft))
            return;

        if (launched && aircraft.radarAlt > AirborneHeight)
        {
            launched = false;
            noseUpActive = true;
            rollLevelActive = true;
            noseUpStartTime = Time.time;
            noseUpStartPitch = TargetCalc.GetAngleOnAxis(
                aircraft.transform.up,
                Vector3.up,
                aircraft.transform.right
            );
            levelUntil = Time.time + LevelTime;
            Dbg.LogInfo(
                $"Airborne, pitching from {noseUpStartPitch:F1}° to {TargetNosePitchDeg:F1}°"
            );
        }

        if (!noseUpActive)
            return;

        if (Time.time >= levelUntil)
        {
            noseUpActive = false;
            return;
        }

        float userPitch = ReInput.players.GetPlayer(0).GetAxis("Pitch");
        if (Mathf.Abs(userPitch) > OverrideDeadzone)
        {
            noseUpActive = false;
            Dbg.LogInfo("Pitch input, nose-up cancelled");
            return;
        }

        Transform plane = aircraft.transform;
        float pitch = TargetCalc.GetAngleOnAxis(plane.up, Vector3.up, plane.right);

        // Where the nose should be by now
        float t = (Time.time - noseUpStartTime) / LevelTime;
        float wanted = Mathf.SmoothStep(noseUpStartPitch, TargetNosePitchDeg, t);

        float stick = -Mathf.Clamp01((wanted - pitch) * NoseUpGain);
        aircraft.controlInputs.pitch = Mathf.Min(aircraft.controlInputs.pitch, stick);
    }

    private static void ApplyWingsLevel(Aircraft aircraft)
    {
        if (!GameManager.IsLocalAircraft(aircraft) || !rollLevelActive || Time.time >= levelUntil)
            return;

        float userRoll = ReInput.players.GetPlayer(0).GetAxis("Roll");
        if (Mathf.Abs(userRoll) > OverrideDeadzone)
        {
            rollLevelActive = false;
            Dbg.LogInfo("Roll input, wings-level cancelled");
            return;
        }

        var rb = aircraft.CockpitRB();
        if (rb == null)
            return;

        Transform plane = aircraft.transform;
        Vector3 levelUp = Vector3.ProjectOnPlane(Vector3.up, plane.forward).normalized;
        float rollAngle = Vector3.SignedAngle(plane.up, levelUp, plane.forward);
        float rollRate = plane.InverseTransformDirection(rb.angularVelocity).z;

        float correction = -rollAngle * RollGain + rollRate * RollDamping;

        aircraft.controlInputs.roll = Mathf.Clamp(
            aircraft.controlInputs.roll + Mathf.Clamp(correction, -1f, 1f),
            -1f,
            1f
        );
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.Low)]
    static void PostLaunchPrefix(Aircraft __instance)
    {
        ApplyNoseUp(__instance);
        ApplyWingsLevel(__instance);
    }

    // --- Hold ----------------------------------------------------------------
    private static string HoldStill(Aircraft aircraft)
    {
        float throttle = aircraft.controlInputs.throttle;
        if (throttle < 0.1f)
            return $"Not holding, throttle {throttle * 100f:F0}% (needs 10%)";

        Rigidbody deck = aircraft.hit.collider?.attachedRigidbody;

        CollectBodies(aircraft);

        Rigidbody main = aircraft.CockpitRB();
        Vector3 deckVelocity = deck != null ? deck.GetPointVelocity(main.position) : Vector3.zero;
        float drift = (main.linearVelocity - deckVelocity).magnitude; // before we reset it

        foreach (Rigidbody body in bodies)
        {
            body.linearVelocity =
                deck != null ? deck.GetPointVelocity(body.position) : Vector3.zero;
            body.angularVelocity = deck != null ? deck.angularVelocity : Vector3.zero;
        }

        string surface = aircraft.hit.collider != null ? aircraft.hit.collider.name : "none";
        return $"Surface: {surface} | DeckRB: {deck != null} | DeckSpeed: {deckVelocity.magnitude:F1} m/s "
            + $"| Drift: {drift:F2} m/s | Kinematic: {main.isKinematic} | Bodies: {bodies.Count}";
    }

    // Cancels any yaw relative to the deck, leaving pitch and roll free
    private static void LockYaw(Aircraft aircraft)
    {
        Rigidbody main = aircraft.CockpitRB();
        Rigidbody deck =
            aircraft.hit.collider != null ? aircraft.hit.collider.attachedRigidbody : null;

        float deckYaw = deck != null ? deck.angularVelocity.y : 0f;
        Vector3 spin = Vector3.up * (deckYaw - main.angularVelocity.y);
        Vector3 pivot = main.position;

        // All bodies turn together, so the joints aren't strained
        foreach (Rigidbody body in bodies)
        {
            body.linearVelocity += Vector3.Cross(spin, body.position - pivot);
            body.angularVelocity += spin;
        }
    }

    // --- Helpers -------------------------------------------------------------
    private static bool TryGetCarrierRemaining(Aircraft aircraft, out float remaining)
    {
        remaining = 0f;
        Vector3 pos = aircraft.transform.position;

        if (lockedRunway == null && !TryLockStrip(aircraft))
            return false;

        // Read positions every step, since the carrier moves
        Vector3 start = lockedRunway.Start.position;
        Vector3 end = lockedRunway.End.position;
        if (lockedReversed)
            (start, end) = (end, start);

        Vector3 strip = Vector3.ProjectOnPlane(end - start, Vector3.up);
        float along = Vector3.Dot(pos - start, strip.normalized);
        remaining = Mathf.Max(strip.magnitude - along, 0f);
        return true;
    }

    private static void CollectBodies(Aircraft aircraft)
    {
        bodies.Clear();
        bodies.Add(aircraft.CockpitRB());

        foreach (UnitPart part in aircraft.partLookup)
        {
            if (part != null && !part.IsDetached() && part.rb != null)
                bodies.Add(part.rb);
        }
    }

    // --- Logging -------------------------------------------------------------
    private static void Stop(string key, string message)
    {
        lockedRunway = null;
        Log(key, message);
    }

    // Logs only when the state changes, so changing speed doesn't spam the log
    private static void Log(string key, string message)
    {
        bool changed = key != lastState;
        bool repeat =
            (key == "Active" || key == "Hold" || key == "Brake") && Time.time >= nextLogTime;

        if (!changed && !repeat)
            return;

        lastState = key;
        nextLogTime = Time.time + LogInterval;
        Dbg.LogInfo($"[Catapult] {message}");
    }
}
