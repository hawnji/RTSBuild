// Usage: dotnet run -- [folder]   (default: Assets/_Project/Resources/Models). Exit code = number of bad files.
using System;
using System.IO;
using System.Linq;
using RTS.Client;

string dir = args.Length > 0 ? args[0] : Path.Combine("..", "..", "Assets", "_Project", "Resources", "Models");
int bad = 0, files = 0;
foreach (var path in Directory.GetFiles(dir, "*.bytes").OrderBy(p => p))
{
    files++;
    string name = Path.GetFileNameWithoutExtension(path);
    try
    {
        var f = RtsmFile.Read(File.ReadAllBytes(path));
        var issues = new System.Collections.Generic.List<string>();
        int tris = 0; bool team = false;
        float minY = float.MaxValue, maxY = float.MinValue, maxXZ = 0;
        foreach (var p in f.Parts)
        {
            tris += p.Indices.Length / 3;
            int inside = InsideOut(p);
            if (inside * 100 > p.Indices.Length / 3) issues.Add($"{p.Name}: {inside} inside-out triangles");
            for (int i = 0; i < p.VertexCount; i++)
            {
                float nx = p.Normals[i * 3], ny = p.Normals[i * 3 + 1], nz = p.Normals[i * 3 + 2];
                float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                if (float.IsNaN(len) || MathF.Abs(len - 1) > 0.02f) { issues.Add($"{p.Name}: normal {i} has length {len}"); break; }
                float y = p.Positions[i * 3 + 1] + p.Pivot[1];
                maxY = MathF.Max(maxY, y);
                // The superweapon missile (Extra) starts below ground on purpose; guns and cranes may overhang.
                if (p.Name != "Extra") minY = MathF.Min(minY, y);
                if (p.Name == "Body") maxXZ = MathF.Max(maxXZ, MathF.Max(MathF.Abs(p.Positions[i * 3] + p.Pivot[0]), MathF.Abs(p.Positions[i * 3 + 2] + p.Pivot[2])));
                // team paint is stored as (k, 0, k), where k is the baked shading
                if (p.Colors[i * 4 + 1] == 0 && p.Colors[i * 4] == p.Colors[i * 4 + 2] && p.Colors[i * 4] > 60) team = true;
            }
        }
        if (f.Parts[0].Name != "Body") issues.Add("first part is not Body");
        if (!team && !name.EndsWith("_ne")) issues.Add("no team-colour vertices");   // neutral structures have no owner colour
        if (minY < -0.05f && !f.Floating) issues.Add($"geometry below ground ({minY:0.00})");
        float limit = f.FootW > 0 ? MathF.Max(f.FootW, f.FootH) * 0.5f + 0.05f : f.Floating ? 1.45f : 1.25f;
        if (maxXZ > limit) issues.Add($"wider than expected ({maxXZ:0.00} > {limit:0.00})");
        if (tris > 40000) issues.Add($"too many triangles ({tris})");
        string parts = string.Join(" ", f.Parts.Select(p => $"{p.Name}:{p.Indices.Length / 3}"));
        Console.WriteLine($"{(issues.Count == 0 ? "OK  " : "BAD ")} {name,-26} {tris,6} tris  h={maxY:0.00}  {parts}");
        foreach (var s in issues) Console.WriteLine("       " + s);
        if (issues.Count > 0) bad++;
    }
    catch (Exception ex) { bad++; Console.WriteLine($"BAD  {name}: {ex.Message}"); }
}
Console.WriteLine($"{files} models, {bad} with problems");
return bad;

// Triangles whose winding (Unity convention) points away from their stored normals.
static int InsideOut(RtsmFile.Part p)
{
    int n = 0;
    for (int t = 0; t < p.Indices.Length; t += 3)
    {
        int a = p.Indices[t] * 3, b = p.Indices[t + 1] * 3, c = p.Indices[t + 2] * 3;
        var P = p.Positions; var N = p.Normals;
        float ux = P[b] - P[a], uy = P[b + 1] - P[a + 1], uz = P[b + 2] - P[a + 2];
        float vx = P[c] - P[a], vy = P[c + 1] - P[a + 1], vz = P[c + 2] - P[a + 2];
        float d = (uy * vz - uz * vy) * (N[a] + N[b] + N[c]) + (uz * vx - ux * vz) * (N[a + 1] + N[b + 1] + N[c + 1])
                + (ux * vy - uy * vx) * (N[a + 2] + N[b + 2] + N[c + 2]);
        if (d < 0) n++;
    }
    return n;
}
