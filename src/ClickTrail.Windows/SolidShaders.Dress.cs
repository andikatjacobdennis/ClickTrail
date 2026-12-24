using System.Globalization;
using System.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>The shaders for surfaces that have more than a colour: pictures, patterns, bumps, glow, waves, a hologram, a thing that is being built, and the author's own shader.</summary>
internal static partial class SolidShaders
{
    private const string Dress = """
        cbuffer Dressed : register(b2)
        {
            float4 Has;                  // 1 for a picture; a normal map; a picture of heights; one of roughness and metal
            float4 Laid;                 // the pattern's number (0: none), how strong its heights are, where the picture has holes, 1 for a picture of its glow
            float4 ColourA;              // w: 1 when it is the thing's own colour
            float4 ColourB;              // w: how far another colour has been painted over it
            float4 Large;                // how large one of the pattern is, its turning (cosine, sine), how soft it is
            float4 Shines;               // the colour of the light it gives; w: 1 when that is its own colour
            float4 Moved;                // how strong that light is, how high its waves are, the moment, a number for chance
            float4 Scan;                 // up to which height it is there, how wide the line on top is, how bright; 1 while it is being built
            float4 Sort;                 // 1: a hologram
        };
        Texture2D Picture_ : register(t12);
        Texture2D NormalMap : register(t13);
        Texture2D Heights : register(t14);
        Texture2D RoughMetal : register(t15);
        Texture2D GlowMap : register(t16);

        // ---------------------------------------------------------------- patterns: each worked out for the whole width of a point, so that it is calm far away

        // How much of a stretch as wide as w round x lies in the second half of each unit.
        float Bars(float x, float w)
        {
            w = max(w, 1e-4);
            float a = x - w * 0.5, b = x + w * 0.5;
            return saturate((floor(b) * 0.5 + max(0, frac(b) - 0.5) - floor(a) * 0.5 - max(0, frac(a) - 0.5)) / w);
        }
        // The same for lines round every whole number, so wide.
        float Lines_(float x, float w, float wide)
        {
            w = max(w, 1e-4);
            float a = x - w * 0.5 + wide * 0.5, b = x + w * 0.5 + wide * 0.5;
            return saturate((floor(b) * wide + min(frac(b), wide) - floor(a) * wide - min(frac(a), wide)) / w);
        }
        float2 BrickOf(float2 uv, out float2 cell)
        {
            cell.y = floor(uv.y);
            uv.x += frac(cell.y * 0.5);
            cell.x = floor(uv.x);
            return frac(uv);
        }
        float BrickHigh(float2 uv)
        {
            float2 cell, f = BrickOf(uv, cell), e = min(f, 1 - f) / float2(0.042, 0.115);
            return smoothstep(0.30, 1.05, min(e.x, e.y));
        }

        // Heights as leaning of the face. dh: how much they change over one point to the right and one down; high: in units of the scene.
        float3 Raised(float3 p, float3 n, float2 dh, float high)
        {
            float3 x = ddx(p), y = ddy(p), a = cross(y, n), b = cross(n, x);
            float det = dot(x, a);
            return normalize(abs(det) * n - high * sign(det) * (dh.x * a + dh.y * b) + n * 1e-12);
        }
        // How large one repeat of the picture is on the thing.
        float One(float3 p, float2 uv)
        {
            float3 x = ddx(p), y = ddy(p);
            float2 a = ddx(uv), b = ddy(uv);
            return sqrt((dot(x, x) + dot(y, y)) / max(1e-12, dot(a, a) + dot(b, b)));
        }
        // A direction from a normal map (red to the right, green up) as one of the scene.
        float3 Leaning(float3 p, float3 n, float2 uv, float3 m)
        {
            float3 x = ddx(p), y = ddy(p), a = cross(y, n), b = cross(n, x);
            float2 u = ddx(uv), w = ddy(uv);
            float3 t = a * u.x + b * w.x, s = a * u.y + b * w.y;
            float k = sign(dot(x, a)) / sqrt(max(max(dot(t, t), dot(s, s)), 1e-24));
            return normalize(t * k * m.x + s * k * m.y + n * m.z);
        }

        // Waves that run over it, from many sides at once: how its face leans.
        float3 Waves(float3 p, float3 n, float high, float now)
        {
            static const float4 wave[7] = { float4(0.93, 0.36, 3.1, 1.9), float4(-0.42, 0.91, 4.3, 2.3), float4(0.71, -0.70, 5.9, 2.7), float4(-0.88, -0.47, 7.7, 3.1), float4(0.17, 0.98, 10.3, 3.6), float4(0.99, -0.13, 13.9, 4.2), float4(-0.60, 0.80, 18.7, 4.9) };
            float3 x = normalize(cross(abs(n.z) > 0.9 ? float3(0, 1, 0) : float3(0, 0, 1), n)), y = cross(n, x);
            float2 q = float2(dot(p, x), dot(p, y)), lean = 0;
            [unroll] for (int k = 0; k < 7; k++) lean += wave[k].xy * cos(dot(q, wave[k].xy) * wave[k].z - now * wave[k].w + k * 1.7) * (0.20 / (1 + k * 0.35));
            return normalize(n - (x * lean.x + y * lean.y) * high * 1.5);
        }

        float3 Patterned(Seen i, int kind, float3 a, float3 b, inout Stuff s, float3 n)
        {
            [branch] if (kind <= 3)
            {   // these go through the whole body
                float3 q = i.q / max(0.001, Large.x);
                q = float3(q.x * Large.y - q.y * Large.z, q.x * Large.z + q.y * Large.y, q.z) + Moved.w * 17.3;
                float w = length(fwidth(q));
                if (kind == 1)
                {   // wood: rings round an axis a little off, and fine pores along it
                    float2 r = float2(q.y + 6.1, q.z * 0.9 + 8.3) + (float2(Cloudy(q * float3(0.10, 0.32, 0.32)), Cloudy(q * float3(0.10, 0.32, 0.32) + 9)) - 0.5) * 2.6;
                    float ring = frac(length(r) + Cloudy(q * float3(0.15, 0.6, 0.6)) * 0.6);
                    float dark = lerp(smoothstep(0.10, 0.92, ring) * (1 - smoothstep(0.92, 1, ring)), 0.45, saturate(w * 1.6));
                    float pore = smoothstep(0.60, 0.80, Noise(float3(q.x * 1.4, q.y * 15, q.z * 15))) * saturate(1.2 - w * 9);
                    s.rough = saturate(s.rough + dark * 0.1 + pore * 0.1);
                    return lerp(a, b, saturate(dark * lerp(1, 0.6, Large.w))) * (1 - pore * 0.20);
                }
                if (kind == 2)
                {   // marble: dark veins where bent layers meet, and finer ones between
                    float3 bend = float3(Cloudy(q * 1.1), Cloudy(q * 1.1 + 5.2), Cloudy(q * 1.1 + 11.7)) - 0.5;
                    float one = 1 - abs(sin(dot(q + bend * 2.4, float3(1.7, 1.1, 1.5)))), two = 1 - abs(sin(dot(q * 2.3 + bend * 4.1, float3(-1.2, 1.9, 1.3)) + 1.3));
                    float vein = pow(one, lerp(9, 3, Large.w)) * 0.75 + pow(two, lerp(14, 5, Large.w)) * 0.30;
                    return lerp(a, b, saturate(vein)) * (0.94 + 0.12 * Cloudy(q * 0.8 + 3));
                }
                float cloud = Cloudy(q), e = 0.05 + Large.w * 0.30 + w * 0.3;
                return lerp(a, b, smoothstep(0.5 - e, 0.5 + e, cloud));
            }
            float2 uv = i.uv, w2 = fwidth(uv) + Large.w * 0.5;
            if (kind == 4) return lerp(a, b, Bars(uv.x * 0.5, w2.x * 0.5));
            if (kind == 5)
            {
                float x = Bars(uv.x * 0.5, w2.x * 0.5), y = Bars(uv.y * 0.5, w2.y * 0.5);
                return lerp(a, b, x + y - 2 * x * y);
            }
            if (kind == 7)
            {
                float2 l = float2(Lines_(uv.x, w2.x, 0.07), Lines_(uv.y, w2.y, 0.07));
                return lerp(a, b, max(l.x, l.y));
            }
            // bricks: each second row half a brick further, no two quite alike
            float2 cell;
            float2 f = BrickOf(uv, cell);
            float2 joint = float2(Lines_(uv.x + frac(cell.y * 0.5), w2.x, 0.05), Lines_(uv.y, w2.y, 0.135));
            float calm = saturate(1.3 - max(w2.x, w2.y) * 2);
            float shade = 0.80 + 0.36 * lerp(0.5, Hash(float3(cell, Moved.w)), calm);
            float rough_ = lerp(0.5, Noise(float3(uv * float2(26, 10), 3)), calm);
            [branch] if (Laid.y > 0 && calm > 0)
            {
                float2 dx = ddx(uv), dy = ddy(uv);
                float h = BrickHigh(uv);
                s.n = Raised(i.p, s.n, float2(BrickHigh(uv + dx) - h, BrickHigh(uv + dy) - h) * calm, Laid.y * 0.035 * One(i.p, uv));
            }
            return lerp(a * shade * (0.88 + 0.24 * rough_), b, max(joint.x, joint.y));
        }

        // ---------------------------------------------------------------- what lies on a surface

        float2 On(Seen i) { return float2(i.uv.x, 1 - i.uv.y); }

        // How much of a hologram is there: more at its rim, and in lines that go up slowly.
        float Ghost(Seen i, float3 n, float3 v)
        {
            float edge = 1 - saturate(dot(n, v)), x = i.p.z * 11 / max(0.5, Room.w * 0.5) - Moved.z * 0.35, lines = Bars(x, fwidth(x) + 0.35);
            return saturate(0.12 + 0.62 * edge * edge + 0.20 * lines);
        }

        // How much of it is there at all; what is above the line of a thing that is being built is not.
        float Kept(Seen i, float3 n, float3 v)
        {
            if (Scan.w > 0.5 && i.p.z > Scan.x) return 0;
            float a = 1;
            if (Laid.z != 0) { float t = Picture_.Sample(Laid_, On(i)).a; a = Laid.z > 0 ? step(Laid.z, t) : t; }
            if (Sort.x > 0.5) a *= Ghost(i, n, v);
            return a;
        }
        bool Gone(Seen i, float a) { return a <= 0 || a < 0.999 && a <= frac(Turn(i.chance.x, Number.x) + Grain(i.at.xy)); }

        void Worn(Seen i, float3 n, float3 v, inout Stuff s, out float3 glow)
        {
            float2 at = On(i);
            float3 own = i.colour.rgb, a = lerp(ColourA.rgb, own, ColourA.w), base = s.colour;
            int kind = (int)(Laid.x + 0.5);
            [branch] if (Has.x > 0.5) base = Picture_.Sample(Laid_, at).rgb * a;
            else if (kind > 0) base = Patterned(i, kind, a, lerp(ColourB.rgb, own, 0), s, n);
            if (ColourB.w > 0) base = lerp(base, own * lerp(0.80, 1.15, saturate(Bright(base) * 1.5)), ColourB.w);
            s.colour = base;
            [branch] if (Has.y > 0.5)
            {
                float3 m = NormalMap.Sample(Laid_, at).xyz * 2 - 1;
                m.xy *= Laid.y;
                s.n = Leaning(i.p, s.n, i.uv, normalize(m + float3(0, 0, 1e-4)));
            }
            [branch] if (Has.z > 0.5)
            {
                float2 dx = ddx(at), dy = ddy(at);
                float h = Heights.Sample(Laid_, at).r;
                s.n = Raised(i.p, s.n, float2(Heights.SampleGrad(Laid_, at + dx, dx, dy).r - h, Heights.SampleGrad(Laid_, at + dy, dx, dy).r - h), Laid.y * 0.045 * One(i.p, i.uv));
            }
            [branch] if (Has.w > 0.5)
            {
                float2 rm = RoughMetal.Sample(Laid_, at).gb;
                s.rough = clamp(s.rough * rm.x, 0.03, 1);
                s.metal *= rm.y;
            }
            // Waves run over what lies open to the sky; the sides of a pool stay clear.
            if (Moved.y > 0) s.n = Waves(i.p, s.n, Moved.y * smoothstep(0.3, 0.8, s.n.z), Moved.z);
            glow = lerp(Shines.rgb, base, Shines.w) * Moved.x;
            [branch] if (Laid.w > 0.5) glow *= GlowMap.Sample(Laid_, at).rgb;
        }

        // The line on top of a thing that is being built, and its open inside.
        float3 Built_(Seen i, float3 c, bool front)
        {
            if (Scan.w < 0.5) return c;
            float d = (Scan.x - i.p.z) / Scan.y, line_ = exp(-d * d) * Scan.z, near = exp(-max(0, d) * 0.16) * Scan.z;
            if (!front) c = lerp(i.colour.rgb * 0.35, Accent.rgb, 0.45 * near + 0.15);
            c = lerp(c, Accent.rgb * lerp(1.0, 0.85, Paper.w), near * 0.45);
            return lerp(c, lerp(Accent.rgb * 2.6 + 0.35, Accent.rgb * 1.5 + 0.12, Paper.w), saturate(line_ * 1.2));
        }
        """;

    /// <summary>What is drawn with them. With OWN_ the author's own shader says what the surface is like.</summary>
    private const string Entries = """

        float4 DressedPS(Seen i) : SV_Target
        {
            float3 v = normalize(Eye.xyz - i.p), n = normalize(i.n);
            bool front = dot(n, v) >= 0;
            if ((front ? i.there.x : i.there.y) < 0.5) discard;
            if (Cut.x == 1 && i.p.z < Floor.x) discard;
            if (!front) n = -n;
            Stuff s = StuffOf(i, n);
            float3 glow;
            float a = Kept(i, n, v);
        #ifdef OWN_
            a *= Theirs_(i, n, s, glow);
        #else
            Worn(i, n, v, s, glow);
        #endif
            if (Gone(i, a)) discard;
            // A face that leans away from the viewer is still seen from the front.
            float away = dot(s.n, v);
            if (away < 0.02) s.n = normalize(s.n + v * (0.02 - away));
            float4 c;
            int look = (int)Number.z;
            if (i.chance.w > 0.95) c = float4(s.colour, 1);
            else if (Sort.x > 0.5)
            {   // a hologram is not lit: it shines itself, on light paper with a deeper colour
                float edge = pow(1 - saturate(dot(n, v)), 2.2);
                float3 own = i.colour.rgb;
                c = float4(lerp(own * (0.55 + 1.5 * edge), own * lerp(0.62, 0.34, edge), Paper.w), 1);
                c.rgb += own * i.more.z * 0.35;
                c.rgb = lerp(c.rgb, Paper.rgb, i.more.w * 0.72);
            }
            else
            {
                float tone;
                float3 lit = Shade(i, s, n, v, tone);
                c = Finish(i, s.colour, lit, tone, s.n, v);
                if (look < 3.5) c.rgb = lerp(c.rgb, s.colour * c.a, i.chance.w * (1 - i.more.w));
            }
            // Its own light is not covered by any shadow.
            if (look != 4 && look != 5) c.rgb += glow * lerp(2.1, 1.6, Paper.w) * (1 - i.more.w * 0.75);
            c.rgb = min(Built_(i, c.rgb, front), 8);
            if (Cut.x == 1) c *= MirrorShare(i.p, i.at.xy) * i.colour.a;
            return c;
        }

        void DressedTherePS(Seen i)
        {
            float3 v = normalize(Eye.xyz - i.p), n = normalize(i.n);
            bool front = dot(n, v) >= 0;
            if ((front ? i.there.x : i.there.y) < 0.5) discard;
            if (Cut.x == 1 && i.p.z < Floor.x) discard;
            if (!front) n = -n;
            float a = Kept(i, n, v);
        #ifdef OWN_
            Stuff s = StuffOf(i, n);
            float3 glow;
            a *= Theirs_(i, n, s, glow);
        #endif
            if (Gone(i, a)) discard;
        }

        float4 DressedGlassPS(Seen i) : SV_Target
        {
            float3 v = normalize(Eye.xyz - i.p), n = normalize(i.n);
            bool front = dot(n, v) >= 0;
            if (!front) n = -n;
            if (Scan.w > 0.5 && i.p.z > Scan.x) discard;
            Stuff s = StuffOf(i, n);
            s.n = n;
            float3 glow = 0;
        #ifndef OWN_
            Worn(i, n, v, s, glow);
        #endif
            float away = dot(s.n, v);
            if (away < 0.02) s.n = normalize(s.n + v * (0.02 - away));
            i.colour.rgb = s.colour;
            float4 c = Glassy(i, s.n, v);
            c.rgb += glow * 1.6;
            c.a = max(c.a, saturate(Bright(glow)));
            if (Scan.w > 0.5) { float d = (Scan.x - i.p.z) / Scan.y, line_ = saturate(exp(-d * d) * Scan.z * 1.2); c = lerp(c, float4(lerp(Accent.rgb * 2.6 + 0.35, Accent.rgb * 1.5 + 0.12, Paper.w), 1), line_); }
            return c;
        }

        void DressedMapPS(Mapped i, out float4 colour : SV_Target)
        {
            if (Scan.w > 0.5 && i.on.z > Scan.x) discard;
            if (Laid.z != 0 && Picture_.SampleLevel(Laid_, float2(i.on.x, 1 - i.on.y), 1).a < (Laid.z > 0 ? Laid.z : 0.5)) discard;
            colour = float4(i.colour, 1);
        }

        void DressedFallPS(Fell i, out float4 most : SV_Target0, out float4 colour : SV_Target1)
        {
            if (Scan.w > 0.5 && i.on.z > Scan.x) discard;
            if (Laid.z != 0 && Picture_.SampleLevel(Laid_, float2(i.on.x, 1 - i.on.y), 1).a < (Laid.z > 0 ? Laid.z : 0.5)) discard;
            FallPS(i, most, colour);
        }
        """;

    private static readonly Dictionary<string, Lazy<(byte[] Surface, byte[] There)>> Theirs = new();

    /// <summary>The author's shader for a surface, built into the way everything is lit.</summary>
    public static (byte[] Surface, byte[] There) Of(ShaderFile file)
    {
        Lazy<(byte[], byte[])> one;
        lock (Theirs)
        {
            if (Theirs.Count > 60) Theirs.Clear();
            if (!Theirs.TryGetValue(file.Key, out one!))
                Theirs[file.Key] = one = new(() =>
                {
                    string text = Shared + Dress + OwnShaders.Given + OwnShaders.NoPicture + OwnShaders.Text(file, ShaderUse.Surface) + Glue(file) + Entries;
                    return (Graphics3D.Build(text, "DressedPS", "ps_5_0", file.Name), Graphics3D.Build(text, "DressedTherePS", "ps_5_0", file.Name));
                });
        }
        return one.Value;
    }

    /// <summary>What hands the author's function what it may ask for, and takes what it says.</summary>
    private static string Glue(ShaderFile file) => $$"""

        #define OWN_ 1
        float3 Screen_(float3 c) { return Encoded(saturate(c)); }
        float3 Light_(float3 c) { c = saturate(c); return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }
        float Theirs_(Seen i, float3 n, inout Stuff s, out float3 glow)
        {
            float2 at = On(i);
            {{OwnShaders.Begin(file)}}
            Theirs::Time = Moved.z; Theirs::Size = Size.xy; Theirs::Unit = Ink.w; Theirs::Share = 0;
            Theirs::Paper = Screen_(Paper.rgb); Theirs::Ink = Screen_(Ink.rgb); Theirs::Accent = Screen_(Accent.rgb); Theirs::Color = Screen_(i.colour.rgb);
            Theirs::Place = i.q; Theirs::Normal = n; Theirs::Glow = 0; Theirs::Rough = s.rough; Theirs::Metal = s.metal; Theirs::Height = 0;
            Theirs::AtX_ = ddx(at); Theirs::AtY_ = ddy(at);
            float4 c = {{(file.Uses[ShaderUse.Surface] == 3 ? "float4(Theirs::Surface(at), 1)" : "Theirs::Surface(at)")}};
            c = Theirs::Sound_(c);
            s.colour = Light_(c.rgb);
            s.rough = clamp(Theirs::Sound_(Theirs::Rough), 0.03, 1); s.metal = saturate(Theirs::Sound_(Theirs::Metal));
            float h = clamp(Theirs::Sound_(Theirs::Height), -10, 10);
            s.n = Raised(i.p, n, float2(ddx(h), ddy(h)), 0.1);
            glow = Light_(Theirs::Sound_(Theirs::Glow)) * max(1, max(Theirs::Glow.r, max(Theirs::Glow.g, Theirs::Glow.b)));
            return saturate(c.a);
        }
        """;
}
