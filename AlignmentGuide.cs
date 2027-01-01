// ============================================================================
// AlignmentGuide.cs
// Finds the carrier catapult strip under the aircraft and measures how well
// it is lined up for launch. The HUD and Catapult read AlignmentStatus.
//
// Notes:
//   - Only carrier strips are considered (runway's airbase AttachedAirbase),
//     and only the shortest runway on each carrier.
//   - The aircraft must be near the deck (radarAlt <= Catapult.GroundHeight),
//     within MaxBehindStart, SearchHalfWidth and SearchAngle of the strip.
//   - AlignmentStatus: MoveRight (+ go right), TurnRight (+ turn right),
//     Remaining strip ahead, plus Centered, Parallel and Aligned.
//
// Check these if a game update breaks something:
//   Aircraft: NetworkHQ, radarAlt, transform, hit.collider
//   FactionHQ: GetAirbases()
//   Airbase: name, runways, AttachedAirbase (true for carriers)
//   Airbase.Runway: Start, End, airbase
//   Ours: Catapult.GroundHeight, Dbg
// ============================================================================

using System.Collections.Generic;
using UnityEngine;

namespace Catapult;

public readonly struct AlignmentStatus
{
    // --- Fields --------------------------------------------------------------
    public readonly bool HasStrip;
    public readonly float MoveRight; // m to the line: + go right, - go left
    public readonly float TurnRight; // degrees to parallel: + turn right, - turn left

    public readonly float Remaining; // m of strip ahead

    // --- Properties ----------------------------------------------------------
    public bool Centered => HasStrip && Mathf.Abs(MoveRight) <= AlignmentGuide.MaxOffset;
    public bool Parallel => HasStrip && Mathf.Abs(TurnRight) <= AlignmentGuide.MaxHeadingError;
    public bool Aligned => Centered && Parallel;

    public AlignmentStatus(float moveRight, float turnRight, float remaining)
    {
        HasStrip = true;
        MoveRight = moveRight;
        TurnRight = turnRight;
        Remaining = remaining;
    }
}

public static class AlignmentGuide
{
    // --- Limits --------------------------------------------------------------
    public const float MaxOffset = 1f; // m
    public const float MaxHeadingError = 1f; // degrees
    private const float MaxBehindStart = 1000f; // m
    private const float SearchHalfWidth = 15f; // m
    private const float LogInterval = 0.5f; // s
    private const float MaxGuideSpeed = 15f; // m/s (54 km/h), faster than this isn't taxiing

    private const float PivotFraction = 0.33f; // 0 = rear wheels, 0.5 = middle, 1 = front

    // --- State ---------------------------------------------------------------
    private static float nextLogTime;
    private static Airbase.Runway lastLogged;

    // The HUD reads this
    public static AlignmentStatus Current { get; private set; }

    private static Aircraft cachedFor;
    private static Vector3 gearCenter; // local to the aircraft

    // --- Update --------------------------------------------------------------
    public static void Update(Aircraft aircraft)
    {
        Current = default;

        if (!Catapult.Launching && aircraft.speed > MaxGuideSpeed)
            return;

        if (
            aircraft.radarAlt > Catapult.GroundHeight
            || !TryFindStrip(aircraft, out var runway, out bool reversed)
        )
            return;

        if (runway != lastLogged)
        {
            lastLogged = runway;
            Dbg.LogInfo(
                $"[Strip] {runway.airbase.name} "
                    + $"| index {System.Array.IndexOf(runway.airbase.runways, runway)} "
                    + $"| length {Vector3.Distance(runway.Start.position, runway.End.position):F0} m "
                    + $"| landing {runway.Landing} | surface {aircraft.hit.collider?.name}"
            );
        }

        Vector3 start = runway.Start.position;
        Vector3 end = runway.End.position;
        if (reversed)
            (start, end) = (end, start);

        Vector3 dir = Vector3.ProjectOnPlane(end - start, Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, dir);
        Vector3 nose = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);

        float length = Vector3.ProjectOnPlane(end - start, Vector3.up).magnitude;
        float along = Vector3.Dot(aircraft.transform.position - start, dir);

        Vector3 point = GetGearCenter(aircraft);

        Current = new AlignmentStatus(
            -Vector3.Dot(point - start, right),
            Vector3.SignedAngle(nose, dir, Vector3.up),
            length - along
        );
        if (Time.time >= nextLogTime)
        {
            nextLogTime = Time.time + LogInterval;
            Dbg.LogInfo(
                $"[Align] Aligned: {Current.Aligned} | Move right: {Current.MoveRight:F1}m "
                    + $"| Turn right: {Current.TurnRight:F1}°"
            );
        }
    }

    // --- Strip search --------------------------------------------------------
    public static bool TryFindStrip(Aircraft aircraft, out Airbase.Runway found, out bool reversed)
    {
        found = null;
        reversed = false;
        if (aircraft.NetworkHQ == null)
            return false;

        Vector3 pos = aircraft.transform.position;
        Vector3 nose = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
        float bestOffset = SearchHalfWidth;

        foreach (Airbase airbase in aircraft.NetworkHQ.GetAirbases())
        {
            if (airbase == null || airbase.runways == null)
                continue;

            foreach (var runway in airbase.runways)
            {
                if (
                    runway == null
                    || runway.Start == null
                    || runway.End == null
                    || runway.airbase == null
                    || !runway.airbase.AttachedAirbase
                )
                    continue;

                if (!IsShortest(airbase, runway))
                    continue;

                Vector3 start = runway.Start.position;
                Vector3 end = runway.End.position;
                bool flip = Vector3.Dot(nose, end - start) < 0f;
                if (flip)
                    (start, end) = (end, start);

                Vector3 strip = Vector3.ProjectOnPlane(end - start, Vector3.up);
                float length = strip.magnitude;
                if (length < 1f || Vector3.Angle(nose, strip) > HudText.SearchAngle)
                    continue;

                Vector3 dir = strip / length;
                Vector3 fromStart = Vector3.ProjectOnPlane(pos - start, Vector3.up);
                float along = Vector3.Dot(fromStart, dir);
                float offset = (fromStart - dir * along).magnitude;

                if (
                    along < -MaxBehindStart
                    || along > length
                    || Mathf.Abs(pos.y - start.y) > 10f
                    || offset > bestOffset
                )
                    continue;

                bestOffset = offset;
                found = runway;
                reversed = flip;
            }
        }

        return found != null;
    }

    private static Vector3 GetGearCenter(Aircraft aircraft)
    {
        if (aircraft != cachedFor)
        {
            var wheels = new List<Vector3>();

            foreach (var gear in Object.FindObjectsByType<LandingGear>(FindObjectsSortMode.None))
            {
                if (gear.aircraft == aircraft && gear.axle != null)
                    wheels.Add(aircraft.transform.InverseTransformPoint(gear.axle.position));
            }

            if (wheels.Count < 2)
                return aircraft.transform.position; // try again next step

            wheels.Sort((a, b) => b.z.CompareTo(a.z)); // front wheel first

            Vector3 rear = Vector3.zero;
            for (int i = 1; i < wheels.Count; i++)
                rear += wheels[i];
            rear /= wheels.Count - 1;

            gearCenter = Vector3.Lerp(rear, wheels[0], PivotFraction);
            cachedFor = aircraft;
        }

        return aircraft.transform.TransformPoint(gearCenter);
    }

    // True if no other runway on this carrier is shorter
    private static bool IsShortest(Airbase airbase, Airbase.Runway candidate)
    {
        float length = Vector3.Distance(candidate.Start.position, candidate.End.position);

        foreach (var other in airbase.runways)
        {
            if (other == null || other == candidate || other.Start == null || other.End == null)
                continue;

            if (Vector3.Distance(other.Start.position, other.End.position) < length)
                return false;
        }

        return true;
    }
}
