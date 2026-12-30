using System;
using Potato;
using UnityEngine;

internal sealed partial class VirtualFixture
{
    // The blocks of an image cover all of its filled cells once, and neighbours have the same corners to the last bit.
    private static void BlockParts()
    {
        var r = new System.Random(5);
        for (int round = 0; round < 200; round++)
        {
            var filled = new uint[DecoBatch.BlockGrid];
            for (int i = 0; i < 60; i++) filled[r.Next(3, 29)] |= 1u << r.Next(3, 29);
            var coarse = DecoBatch.Coarse(filled);
            for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++)
                Check((filled[y] >> x & 1) == 0 || (coarse[y / 2] >> x / 2 & 1) != 0, "Coarse block");
            var use = round % 2 == 0 ? filled : coarse;
            int count = DecoBatch.Blocks(use);
            var to = new Vector4[count * 4];
            // The whole texture or a part of it, and both diagonals.
            float u0 = round % 4 < 2 ? 0 : 3 / 64f, u1 = round % 4 < 2 ? 1 : 60 / 64f, v0 = round % 4 < 2 ? 0 : 5 / 64f, v1 = round % 4 < 2 ? 1 : 59 / 64f;
            Vector2 a = new(u0, v0), b = new(u0, v1), d = new(u1, v0);
            if (round % 8 >= 4) (a, b, d) = (new(u0, v1), new(u1, v1), new(u0, v0));
            DecoBatch.WriteBlocks(use, a, b, d, to, 0);
            var known = new System.Collections.Generic.Dictionary<(int, int), Vector4>();
            double area = 0, want = 0;
            int grid = use.Length, at = 0;
            for (int y = 0; y < grid; y++) for (int x = 0; x < grid; x++)
            {
                if ((use[y] >> x & 1) == 0) continue;
                want += Math.Max(0, Math.Min((x + 1.0) / grid, u1) - Math.Max((double)x / grid, u0)) * Math.Max(0, Math.Min((y + 1.0) / grid, v1) - Math.Max((double)y / grid, v0));
                area += (to[at + 2].x - to[at].x) * (double)(to[at + 2].y - to[at].y);
                foreach (var (cx, cy, k) in new[] { (x, y, 0), (x, y + 1, 1), (x + 1, y + 1, 2), (x + 1, y, 3) })
                {
                    var p = to[at + k];
                    if (known.TryGetValue((cx, cy), out var same)) Check(same.x == p.x && same.y == p.y && same.z == p.z && same.w == p.w, "Shared block corner");
                    known[(cx, cy)] = p;
                    double u = a.x + (b.x - a.x) * (double)p.z + (d.x - a.x) * (double)p.w, v = a.y + (b.y - a.y) * (double)p.z + (d.y - a.y) * (double)p.w;
                    Check(Math.Abs(u - p.x) < 1e-6 && Math.Abs(v - p.y) < 1e-6 && p.z >= 0 && p.z <= 1 && p.w >= 0 && p.w <= 1, "Block place");
                }
                at += 4;
            }
            Check(at == to.Length && Math.Abs(area - want) < 1e-5, "Block area");
        }
        Console.WriteLine("Blocks of sparse images: 200 layouts PASS");
    }
}
