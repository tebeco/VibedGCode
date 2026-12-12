using System.Numerics;

namespace GCode.Editor.Features.Machine;

internal static class TableMesh
{
    internal static float Thickness(Vector3 size) => Math.Clamp(Math.Min(size.X, size.Y) * .13f, 1, 10);

    // Leave room for the corners of a rectangular blank at every angle.
    internal static float RotaryRadius(Vector3 size) => .56f * float.Hypot(size.X, size.Y);

    internal static Mesh BuildRotary(Vector3 size)
    {
        var mesh = new Mesh();
        float radius = RotaryRadius(size), thickness = Thickness(size);
        const int sides = 96;
        const uint baseSteel = 0x384E66, shadow = 0x172334, steel = 0x536D87, bevel = 0x8097AD;

        // Revolve the profile from the underside up to the faceplate. Radial
        // slots and a single bright index mark make the rotation visible.
        var ring = new Vector3[sides];
        var next = new Vector3[sides];
        Array.Fill(ring, new Vector3(0, 0, -size.Z - thickness));
        Band(.92f, 1, shadow);
        Band(.92f, .73f, baseSteel);
        Band(.98f, .73f, shadow);
        Band(1, .61f, steel);
        Band(1, .10f, baseSteel);
        Band(.985f, 0, bevel);
        Band(.90f, 0, steel);
        Band(.89f, 0, shadow);
        Band(.70f, 0, steel);
        Band(.69f, 0, shadow);
        Band(.32f, 0, steel);
        Band(0, 0, baseSteel);
        return mesh;

        void Band(float r, float depth, uint color)
        {
            for (int i = 0; i < sides; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
                next[i] = new(r * radius * cos, r * radius * sin, -size.Z - depth * thickness);
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                bool slot = depth == 0 && r > 0 && i % (sides / 6) == 0;
                bool index = i == 1 && depth <= .1f && r >= .90f;
                mesh.Quad(ring[i], ring[j], next[j], next[i], index ? 0x55E0C4 : slot ? shadow : color);
            }
            (ring, next) = (next, ring);
        }
    }

    internal static Mesh Build(Vector3 size)
    {
        var mesh = new Mesh();
        float width = size.X * 1.24f, depth = size.Y * 1.30f;
        float thickness = Thickness(size);
        float top = -size.Z, deck = top - thickness * 0.47f;
        float bevel = Math.Min(thickness * 0.055f, Math.Min(width, depth) * 0.005f);
        const uint baseSteel = 0x384E66, shadow = 0x172334, steel = 0x536D87;

        Slab(0, width, top - thickness, deck, baseSteel, 0x2F4257);

        // The narrow webs and wider caps leave actual undercuts between the rails.
        const int rails = 6;
        float pitch = width * 0.84f / rails;
        float shoulder = deck + thickness * 0.22f;
        for (int i = 0; i < rails; i++)
        {
            float center = (i - (rails - 1) / 2f) * pitch;
            Slab(center, pitch * 0.69f, deck, shoulder, shadow, shadow);
            Slab(center, pitch * 0.87f, shoulder, top, baseSteel, steel);
        }

        float radius = Math.Min(Math.Min(width * 0.026f, depth * 0.05f), thickness * 0.4f);
        foreach (int side in new[] { -1, 1 })
        {
            Bolt(new(side * width * 0.46f, -depth * 0.41f, deck), radius);
            Bolt(new(side * width * 0.46f, depth * 0.41f, deck), radius);
        }
        return mesh;

        void Slab(float x, float span, float bottom, float upper, uint side, uint face)
        {
            Vector3 Corner(int i, float z, float inset) => new(
                x + (i is 0 or 3 ? -1 : 1) * (span / 2 - inset),
                (i < 2 ? -1 : 1) * (depth / 2 - inset), z);

            mesh.Quad(Corner(0, bottom, 0), Corner(3, bottom, 0),
                Corner(2, bottom, 0), Corner(1, bottom, 0), shadow);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                var b = Corner(i, upper - bevel, 0);
                var c = Corner(j, upper - bevel, 0);
                mesh.Quad(Corner(i, bottom, 0), Corner(j, bottom, 0), c, b, side);
                mesh.Quad(b, c, Corner(j, upper, bevel), Corner(i, upper, bevel), 0x8097AD);
            }
            mesh.Quad(Corner(0, upper, bevel), Corner(1, upper, bevel),
                Corner(2, upper, bevel), Corner(3, upper, bevel), face);
        }

        void Bolt(Vector3 center, float r)
        {
            Vector3 Point(int i, float scale, float z)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / 12);
                return center + new Vector3(cos * scale, sin * scale, z) * r;
            }

            for (int i = 0; i < 12; i++)
            {
                int j = (i + 1) % 12;
                mesh.Quad(Point(i, 1, 0), Point(j, 1, 0), Point(j, 1, .32f), Point(i, 1, .32f), shadow);
                mesh.Quad(Point(i, 1, .32f), Point(j, 1, .32f), Point(j, .84f, .5f), Point(i, .84f, .5f), 0xAEC3D5);
            }
            // Two outer facets meet each flat of the recessed hexagonal socket.
            for (int i = 0; i < 12; i += 2)
            {
                var middle = Point(i + 1, .84f, .5f);
                var a = Point(i, .45f, .5f);
                var b = Point(i + 2, .45f, .5f);
                var c = Point(i + 2, .45f, .15f);
                var d = Point(i, .45f, .15f);
                mesh.Quad(Point(i, .84f, .5f), middle, b, a, 0x758FA9);
                mesh.Add(middle, Point(i + 2, .84f, .5f), b, 0x758FA9);
                mesh.Quad(a, b, c, d, baseSteel);
                mesh.Add(Point(i, 0, .15f), d, c, 0x101C29);
            }
        }
    }
}
