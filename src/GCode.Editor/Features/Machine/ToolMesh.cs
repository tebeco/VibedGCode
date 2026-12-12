using System.Numerics;
using GCode.Simulation;

namespace GCode.Editor.Features.Machine;

/// <summary>Local tool geometry. The origin is the programmed tip and +Z points into the spindle.</summary>
internal static class ToolMesh
{
    internal static float Height(Cutter tool) => tool.CuttingLength + 25;
    internal static float Radius(Cutter tool) => MathF.Max(10f, tool.Radius + 5f);

    internal static Mesh Build(Cutter tool, bool closeUp = false)
    {
        // Preserve the flute lands and six collet slots at both viewing resolutions.
        int detail = closeUp ? 3 : 1;
        int sides = 24 * detail;
        var mesh = new Mesh();
        var ring = new Vector3[sides];
        var next = new Vector3[sides];
        float r = Radius(tool);
        const uint chrome = 0xDDE9F2, steel = 0xA5B6C7, gunmetal = 0x506178, graphite = 0x263346;
        if (tool.Kind == CutterKind.Turn)
        {
            // A flat, unfluted cutting section in a stationary square holder.
            Band(-tool.CuttingLength, tool.Radius, 0xFFE292);
            Band(-tool.CuttingLength * .85f, tool.Radius, 0xF8B848);
            Band(-tool.CuttingLength * .8f, tool.Radius, 0xFFE292);
            Band(0, tool.Radius, 0xCE8831);
            Band(3, tool.Radius, steel);
            Band(3, r - 1, graphite);
            Band(4, r, chrome);
            Band(11, r, gunmetal);
            Band(12, r, 0x55E0C4);
            Band(24, r, gunmetal);
            Band(25, r - 1, chrome);
            Band(25, 0, steel);
            return mesh;
        }

        float straightLength = tool.CuttingLength - tool.TipHeight;
        float twist = MathF.Min(straightLength * 0.62f / tool.Radius, 1.5f * MathF.Tau);
        int slices = straightLength == 0 ? 0 : Math.Clamp((int)MathF.Ceiling(twist / 0.15f), 6, 24) * detail;
        int pitch = sides / tool.Flutes;

        // Sweep a scalloped cross-section around the axis. The lands reach the
        // simulation radius, and the grooves run out as they meet the shank.
        for (int step = 0; step <= slices; step++)
        {
            // A short drill can consist entirely of its point, with no helical body.
            float t = step == slices ? 1 : (float)step / slices;
            float angle = twist * (t - 1);
            float depth = MathF.Min(1, (1 - t) * 8) * (tool.Kind == CutterKind.Drill ? 0.55f : 0.42f);
            for (int i = 0; i < sides; i++)
            {
                float phase = (i % pitch) * 2f / pitch;
                float relief = phase < 1 ? depth * 4 * phase * (1 - phase) : 0;
                next[i] = Point(i, tool.Radius * (1 - relief), tool.TipHeight + t * straightLength, angle);
            }

            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                int face = i % pitch;
                uint gold = face < pitch / 2 ? 0xA96425u
                    : face < pitch / 2 + detail ? 0xFFE292u : 0xF8B848u;
                // For a mill this fan is planar. For a drill its apex is below the flute ring.
                if (step == 0)
                    mesh.Add(Vector3.Zero, next[j], next[i], gold);
                else
                    mesh.Quad(ring[i], ring[j], next[j], next[i], gold);
            }
            (ring, next) = (next, ring);
        }

        Band(4.5f, tool.Radius, steel);
        Band(4.5f, tool.Radius + 1, graphite);
        Band(5.3f, tool.Radius + 2, chrome);
        Band(6.5f, tool.Radius + 2, gunmetal);
        Band(6.5f, r - 1.6f, graphite);
        Band(7.5f, r - 0.8f, steel);
        Band(8.5f, r - 0.8f, chrome);
        Band(9.3f, r, gunmetal);
        Band(10, r, gunmetal, slotted: true);
        Band(14, r, gunmetal, slotted: true);
        Band(14.7f, r, gunmetal);
        Band(15.5f, r - 1, steel);
        Band(15.5f, r - 2.5f, graphite);
        Band(18, r - 2.5f, graphite);
        Band(19, r - 0.2f, steel);
        Band(20, r - 0.2f, gunmetal);
        Band(21.3f, r - 0.2f, 0x55E0C4);
        Band(24.2f, r - 0.2f, steel);
        Band(25, r - 1, chrome);
        Band(25, r - 3.5f, steel);
        Band(24.4f, r - 4, gunmetal);
        var center = new Vector3(0, 0, tool.CuttingLength + 24.4f);
        for (int i = 0; i < sides; i++)
            mesh.Add(center, ring[i], ring[(i + 1) % sides], graphite);
        return mesh;

        // Consecutive bands share a ring, including on the radial shoulders.
        void Band(float z, float radius, uint color, bool slotted = false)
        {
            for (int i = 0; i < sides; i++)
            {
                float inset = slotted && i / detail % 4 < 2 ? 0.9f : 0;
                next[i] = Point(i, radius - inset, tool.CuttingLength + z);
                if (tool.Kind == CutterKind.Turn && z > 0)
                {
                    float half = radius * .78f;
                    next[i].X = Math.Clamp(next[i].X, -half, half);
                    next[i].Y = Math.Clamp(next[i].Y, -half, half);
                }
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                mesh.Quad(ring[i], ring[j], next[j], next[i], slotted && i / detail % 4 == 0 ? graphite : color);
            }
            (ring, next) = (next, ring);
        }

        Vector3 Point(int index, float radius, float z, float angle = 0)
        {
            var (sin, cos) = MathF.SinCos(angle + index * (MathF.Tau / sides));
            return new Vector3(radius * cos, radius * sin, z);
        }
    }
}
