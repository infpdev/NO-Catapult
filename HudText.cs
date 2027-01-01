// ============================================================================
// HudText.cs
// Shows the catapult status on the HUD while lined up on a carrier strip and
// runs the pre-launch checks: stopped, brake held, full throttle.
//
// Notes:
//   - Clones the game's Bearing HUD text for the "CATAPULT" message and adds
//     a HudArrow below it.
//   - Checks run in order: Speed, Brake, Throttle. Each phase waits StepTime
//     then passes or fails; a failed check retries until it passes.
//   - Shows NOT ALIGNED, STRIP TOO SHORT, READY or the current check message.
//   - Off the line (beyond MaxOffset): shows the distance to or from center,
//     with no arrow.
//   - On the line: the arrow shows which way to turn, or becomes a circle
//     once aligned.
//   - Distance text and arrow run from green (small error) to red (large).
//   - RedAngle is also exposed as SearchAngle for AlignmentGuide.
//   - Call Tick every physics step, after AlignmentGuide.Update.
//   - Resets when airborne or finished; re-arms when stopped again.
//
// Check these if a game update breaks something:
//   HUDAppManager: i, GetComponentsInChildren<HUDApp>()
//   Bearing: private field "bearing" (TextMeshProUGUI), gameObject, canvas
//   Aircraft: radarAlt, speed, controlInputs.throttle
//   Rewired: ReInput.players.GetPlayer(0).GetButton("Brake")
//   Ours: Catapult.GroundHeight, Catapult.AirborneHeight, Catapult.Launching,
//         AlignmentGuide.Current, AlignmentGuide.MaxOffset, HudArrow
// ============================================================================

using HarmonyLib;
using Rewired;
using TMPro;
using UnityEngine;

namespace Catapult;

public static class HudText
{
    // --- Limits --------------------------------------------------------------
    private const float StepTime = 0.5f; // s for each "waiting" and "done"
    private const float StoppedSpeed = 0.3f; // m/s, counts as stopped
    private const float MovingSpeed = 1f; // m/s, above this the checks restart
    private const float FullThrottle = 0.99f;

    private const float RedAngle = 90f; // yaw error shown as full red
    private const float RedOffset = 8f; // m off-centre shown as full red
    private const float MinStripLeft = 50f; // m

    // --- State ---------------------------------------------------------------
    private enum Check
    {
        Speed,
        Brake,
        Throttle,
        Complete,
    }

    private enum Phase
    {
        Waiting,
        Failed,
        Done,
    }

    private static Check check;
    private static Phase phase;
    private static float phaseStart;

    private static TextMeshProUGUI text;
    private static HudArrow arrow;
    private static Aircraft lastAircraft;

    private static bool finished;

    public static float SearchAngle => RedAngle;
    internal static bool Finished => finished;

    // True once all checks pass, until alignment is lost
    public static bool Ready => check == Check.Complete;

    // Ignored mid-launch, when the remaining strip naturally runs out
    private static bool TooShort =>
        !Catapult.Launching
        && AlignmentGuide.Current.HasStrip
        && AlignmentGuide.Current.Remaining < MinStripLeft;

    public static void Complete() => finished = true;

    // --- Update loop ---------------------------------------------------------
    // Call every physics step, after CenterlineGuide.Update
    public static void Tick(Aircraft aircraft)
    {
        if (aircraft != lastAircraft)
        {
            Destroy();
            ResetChecks();
            finished = false;
            lastAircraft = aircraft;
        }

        AlignmentStatus status = AlignmentGuide.Current;

        float maxAlt = Catapult.Launching ? Catapult.AirborneHeight : Catapult.GroundHeight;
        bool airborne = aircraft.radarAlt > maxAlt;

        // Ready for another launch once airborne or stopped again
        if (airborne || aircraft.speed < StoppedSpeed)
            finished = false;

        if (airborne || finished)
            ResetChecks();
        else if (!Catapult.Launching) // leave READY alone during a launch
        {
            if (!status.Aligned || TooShort)
                ResetChecks();
            else
            {
                Revalidate(aircraft);
                RunChecks(aircraft);
            }
        }

        if ((text == null || arrow == null) && !TryCreate())
            return;

        bool show = status.HasStrip && !airborne && !finished;
        text.enabled = show;
        arrow.gameObject.SetActive(show && !Ready && !TooShort && status.Centered);
        if (!show)
            return;

        UpdateText(status);
        if (!Ready)
            UpdateArrow(status);
    }

    // --- Checks --------------------------------------------------------------
    private static void Revalidate(Aircraft aircraft)
    {
        if (check == Check.Speed)
            return;

        bool braking = ReInput.players.GetPlayer(0).GetButton("Brake");
        bool lowThrottle = aircraft.controlInputs.throttle < FullThrottle;
        bool launchingNow = Ready && !braking && !lowThrottle;

        if (launchingNow)
            return; // let Catapult start the launch

        if (aircraft.speed >= MovingSpeed)
            ResetChecks();
        else if (!braking && (check > Check.Brake || phase == Phase.Done))
            RollBack(Check.Brake);
        else if (
            lowThrottle
            && (check > Check.Throttle || (check == Check.Throttle && phase == Phase.Done))
        )
            RollBack(Check.Throttle);
    }

    private static void RollBack(Check to)
    {
        check = to;
        SetPhase(Phase.Failed);
    }

    private static void ResetChecks()
    {
        check = Check.Speed;
        SetPhase(Phase.Waiting);
    }

    private static void SetPhase(Phase next)
    {
        phase = next;
        phaseStart = Time.time;
    }

    private static bool Passes(Aircraft aircraft) =>
        check switch
        {
            Check.Speed => aircraft.speed < StoppedSpeed,
            Check.Brake => ReInput.players.GetPlayer(0).GetButton("Brake"),
            Check.Throttle => aircraft.controlInputs.throttle >= FullThrottle,
            _ => true,
        };

    private static void RunChecks(Aircraft aircraft)
    {
        if (check == Check.Complete)
            return;

        bool elapsed = Time.time - phaseStart >= StepTime;

        switch (phase)
        {
            case Phase.Waiting when elapsed:
                SetPhase(Passes(aircraft) ? Phase.Done : Phase.Failed);
                break;

            case Phase.Failed when Passes(aircraft):
                SetPhase(Phase.Done);
                break;

            case Phase.Done when elapsed:
                check++;
                SetPhase(Phase.Waiting);
                break;
        }
    }

    private static string CheckMessage()
    {
        string name = check switch
        {
            Check.Speed => "SPEED CHECK",
            Check.Brake => "BRAKE CHECK",
            _ => "THROTTLE CHECK",
        };

        string fix = check switch
        {
            Check.Speed => "STOP AIRCRAFT",
            Check.Brake => "HOLD BRAKE",
            _ => "SET MAX THROTTLE",
        };

        return phase switch
        {
            Phase.Waiting => $"<color=yellow>{name}: WAITING</color>",
            Phase.Failed => $"<color=red>{name}: FAIL\n{fix}</color>",
            _ => $"<color=green>{name}: DONE</color>",
        };
    }

    // --- HUD -----------------------------------------------------------------
    private static void UpdateText(AlignmentStatus status)
    {
        string message =
            TooShort ? "<color=red>CATAPULT\n<size=70%>STRIP TOO SHORT</size></color>"
            : Ready ? "<color=green>CATAPULT\n<size=70%>READY</size></color>"
            : status.Aligned ? $"CATAPULT\n<size=70%>{CheckMessage()}</size>"
            : $"<color=red>CATAPULT\n<size=70%>NOT ALIGNED{OffsetMessage(status)}</size></color>";

        if (text.text != message)
            text.text = message;
    }

    private static string OffsetMessage(AlignmentStatus status)
    {
        if (status.Centered)
            return "";

        // Nose pointing away from the line means "from", otherwise "to"
        bool movingAway = status.MoveRight * status.TurnRight > 0f;
        string direction = movingAway ? "FROM" : "TO";
        float distance = Mathf.Abs(status.MoveRight);
        string hex = ColorUtility.ToHtmlStringRGB(ErrorColor(distance / RedOffset));

        return $"\n<color=#{hex}>{distance:F1} M {direction} CENTER</color>";
    }

    // 0 = green, 0.5 = yellow, 1 = red
    private static Color ErrorColor(float error) =>
        Color.HSVToRGB((1f - Mathf.Clamp01(error)) / 3f, 1f, 1f);

    // Only shown when centred, so it just handles heading
    private static void UpdateArrow(AlignmentStatus status)
    {
        arrow.IsCircle = status.Aligned;

        float rotation = status.Aligned || status.TurnRight > 0f ? 0f : 180f;
        arrow.rectTransform.localEulerAngles = new Vector3(0f, 0f, rotation);

        Color color = ErrorColor(status.Aligned ? 0f : Mathf.Abs(status.TurnRight) / RedAngle);
        color.a = 0.85f;
        arrow.color = color;
    }

    private static bool TryCreate()
    {
        Destroy();

        var manager = SceneSingleton<HUDAppManager>.i;
        if (manager == null)
            return false;

        Bearing bearing = null;
        foreach (var app in manager.GetComponentsInChildren<HUDApp>(true))
        {
            if (app is Bearing b)
            {
                bearing = b;
                if (b.gameObject.activeInHierarchy)
                    break;
            }
        }
        if (bearing == null)
            return false;

        var source =
            AccessTools.Field(typeof(Bearing), "bearing")?.GetValue(bearing) as TextMeshProUGUI;
        if (source == null || source.canvas == null)
            return false;

        Transform canvas = source.canvas.transform;
        var clone = Object.Instantiate(source.gameObject, canvas, false);
        clone.name = "Catapult_Text";

        text = clone.GetComponent<TextMeshProUGUI>();
        text.enabled = false;
        text.enableAutoSizing = false;
        text.fontSize = source.fontSize * 0.65f;
        text.overflowMode = TextOverflowModes.Overflow;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = TextAlignmentOptions.Top;

        Color c = text.color;
        c.a = 1f; // full opacity
        text.color = c;
        text.fontMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, 0.4f);

        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 1f); // position refers to the top edge
        rect.sizeDelta = new Vector2(300f, 70f);
        rect.anchoredPosition = new Vector2(0f, 180f); // above screen center
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;

        arrow = HudArrow.Create(canvas, new Vector2(0f, 100f), Color.red);
        arrow.gameObject.layer = clone.layer;
        arrow.gameObject.SetActive(false);
        return true;
    }

    public static void Hide()
    {
        Destroy();
        ResetChecks();
        finished = false;
    }

    private static void Destroy()
    {
        if (text != null)
            Object.Destroy(text.gameObject);
        if (arrow != null)
            Object.Destroy(arrow.gameObject);
        text = null;
        arrow = null;
    }
}
