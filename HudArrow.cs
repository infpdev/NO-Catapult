// ============================================================================
// Arrow.cs
// MaskableGraphic that draws the Catapult HUD arrow or circle. The arrow
// points right at 0°; HudText rotates it to point toward the strip line.
// ============================================================================

using UnityEngine;
using UnityEngine.UI;

namespace Catapult;

public class HudArrow : MaskableGraphic
{
    // --- State ---------------------------------------------------------------
    private const float Blur = 4f; // how far the shadow spreads
    private const float ShadowAlpha = 0.7f; // darkness at the shape's edge

    private bool isCircle;

    public bool IsCircle
    {
        get => isCircle;
        set
        {
            if (isCircle == value)
                return;

            isCircle = value;
            SetVerticesDirty(); // redraw with the new shape
        }
    }

    // --- Mesh ----------------------------------------------------------------
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Vector2[] points = Outline(rectTransform.rect);
        int n = points.Length;
        Color shadow = new Color(0f, 0f, 0f, ShadowAlpha);

        // Soft shadow: pairs of (edge, outer) vertices
        for (int i = 0; i < n; i++)
        {
            Vector2 a = Normal(points[(i + n - 1) % n], points[i]);
            Vector2 b = Normal(points[i], points[(i + 1) % n]);
            Vector2 spread = (a + b) / (1f + Vector2.Dot(a, b)) * Blur;

            vh.AddVert(points[i], shadow, Vector2.zero);
            vh.AddVert(points[i] + spread, Color.clear, Vector2.zero);
        }

        for (int i = 0; i < n; i++)
        {
            int here = i * 2;
            int next = (i + 1) % n * 2;
            vh.AddTriangle(here, here + 1, next + 1);
            vh.AddTriangle(here, next + 1, next);
        }

        // Colored shape
        int start = vh.currentVertCount;
        foreach (Vector2 p in points)
            vh.AddVert(p, color, Vector2.zero);

        for (int i = 1; i < n - 1; i++)
            vh.AddTriangle(start, start + i, start + i + 1);
    }

    // Corner points of the shape, clockwise
    private Vector2[] Outline(Rect r)
    {
        if (!isCircle)
            return
            [
                new Vector2(r.xMin, r.yMax),
                new Vector2(r.xMax, r.center.y),
                new Vector2(r.xMin, r.yMin),
            ];

        var points = new Vector2[32];
        float radius = Mathf.Min(r.width, r.height) * 0.5f;
        for (int i = 0; i < points.Length; i++)
        {
            float angle = -i * Mathf.PI * 2f / points.Length;
            points[i] = r.center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
        }
        return points;
    }

    // Outward direction of an edge
    private static Vector2 Normal(Vector2 from, Vector2 to)
    {
        Vector2 d = (to - from).normalized;
        return new Vector2(-d.y, d.x);
    }

    // --- Creation ------------------------------------------------------------
    public static HudArrow Create(Transform parent, Vector2 position, Color color)
    {
        var go = new GameObject("CatapultArrow", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);

        var arrow = go.AddComponent<HudArrow>();
        arrow.color = color;
        arrow.raycastTarget = false;
        arrow.rectTransform.sizeDelta = new Vector2(20f, 24f);
        arrow.rectTransform.anchoredPosition = position;

        return arrow;
    }
}
