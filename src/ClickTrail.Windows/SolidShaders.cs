namespace ClickTrail.Windows;

/// <summary>
/// The shaders of 3D scenes, as text for the system's compiler. A picture is made in many passes, each with the camera, the
/// lights and the lens moved a very little; their average has smooth edges, soft shadows, shaded corners, light from
/// neighbouring faces and a soft background, all from one simple way of drawing.
/// </summary>
internal static partial class SolidShaders
{
    public const int Lamps = 4, Skies = 3;

    private const string Shared = """
        #define LAMPS 4
        #define SKIES 3
        cbuffer Turned : register(b0)
        {
            float4x4 See;                // the world to the picture
            float4 Eye;                  // where the camera is; w: pixels a unit takes at distance 1
            float4 Size;                 // the picture's size in pixels, and 1 over it
            float4 Number;               // this pass, how many passes, the look, how many lamps
            float4 Paper;                // the backdrop's colour; w: 1 when it is light
            float4 Ink;                  // the colour of lines on it; w: pixels of this picture for one at full HD
            float4 Floor;                // its height, how far it reaches, how dark its shadows are, the space of its grid
            float4 FloorAt;              // its middle; w: how much it mirrors
            float4 Room;                 // the middle of all that stands in the light, and how far it reaches
            float4 Sky;                  // how bright it is above, below; the light from the viewer's side; 1 when there is a floor
            float4 Cut;                  // a pass for the mirror: 1; 2 for what is seen all round a thing; its middle
            float4x4 LampMap[LAMPS];     // the world to each lamp's map
            float4 LampWay[LAMPS];       // the way to the lamp in this pass
            float4 LampMid[LAMPS];       // the way to its middle; w: how large it looks
            float4 LampColour[LAMPS];
            float4x4 SkyMap[SKIES];
            float4 SkyWay[SKIES];        // a way the light from all round comes from; w: how much it counts
            float4 Sides;                // how soft the picture's left, upper, right and lower side are, in pixels
            float4 FallBox;              // the part of the ground on which the lamps' shadows fall: its middle, and how far it reaches both ways
            float4 Fine;                 // how large the maps of the lamps, of the sky and of the ground are, and how far the ground's reaches
            float4 RoundTurn;            // what is all round: how it is turned (cosine, sine), how strong it is; 1 when there is such a picture
            float4 Accent;               // the accent colour; w: how far bright things shine beyond their edges
            float4 Spare[2];
        };
        cbuffer Map : register(b1) { float4x4 ToMap; float4 MapNumber; float4 MapBox; };

        Texture2DArray LampMaps : register(t0);
        Texture2DArray SkyMaps : register(t1);
        Texture2DArray SkyColours : register(t2);
        Texture2D Under : register(t3);
        TextureCube Around : register(t4);
        Texture2D Fallen : register(t5);
        Texture2D FallenColour : register(t6);
        Texture2D FallenLamps : register(t7);
        Texture2D First : register(t8);
        Texture2D Second : register(t9);
        Texture2D Third : register(t10);
        Texture2D Fourth : register(t11);
        Texture2D RoomSeen : register(t20);
        SamplerState Soft : register(s0);
        SamplerComparisonState Nearer : register(s1);
        SamplerState Laid_ : register(s2);   // again and again both ways, sharp when it is seen from the side
        SamplerState Wide_ : register(s3);   // round and round, but not over the top

        struct Point_
        {
            float3 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float4 own : COLOR0;
            float4 x : PLACE0; float4 y : PLACE1; float4 z : PLACE2;   // where this copy stands
            float4 tint : TINT0;                                       // its colour and how solid it is
            float4 stuff : STUFF0;                                     // the material's number, rough, metal, coat
            float4 more : STUFF1;                                      // glass, grain, lit, quiet
            float4 chance : STUFF2;                                    // when it is there while it is see-through: front, back, in the maps; 1: its own colours only
        };

        struct Seen
        {
            float4 at : SV_Position;
            float3 p : TEXCOORD0; float3 n : TEXCOORD1; float3 q : TEXCOORD2; float4 colour : TEXCOORD3;
            nointerpolation float4 stuff : TEXCOORD4; nointerpolation float4 more : TEXCOORD5; nointerpolation float4 chance : TEXCOORD6; nointerpolation float2 there : TEXCOORD7;
            float2 uv : TEXCOORD8;
        };

        // 0 to 1, spread evenly over the passes; each thing has its own order.
        float Turn(float step, float now) { return frac(0.5 + (now + 1) * step); }

        // How much of the floor is there: it fades away from its middle, and towards the sides of the picture, so that it never ends at a line.
        float FloorFade(float2 p, float2 at)
        {
            float fade = 1 - smoothstep(0.30, 1, length(p - FloorAt.xy) / Floor.y);
            fade *= fade * (3 - 2 * fade);
            float2 side = min(at * Size.zw, 1 - at * Size.zw);
            return fade * smoothstep(0, 0.20, side.x) * smoothstep(0, 0.16, side.y);
        }

        // The floor mirrors softly: each pass sees it a little beside.
        float2 MirrorShake()
        {
            float a = Number.x * 2.39996, d = sqrt(frac(0.5 + Number.x * 0.618034)) * 3.2 * Ink.w;
            return float2(cos(a), sin(a) * 1.6) * d * 2 * Size.zw;
        }

        // How much of a thing at p is seen in the floor: less the higher it stands and the steeper one looks down.
        float MirrorShare(float3 p, float2 at)
        {
            float3 m = float3(p.xy, 2 * Floor.x - p.z), d = m - Eye.xyz;
            float2 q = Eye.xy + d.xy * ((Eye.z - Floor.x) / max(1e-4, Eye.z - m.z));
            float down = saturate(-normalize(d).z);
            return saturate(1 - (p.z - Floor.x) / (Room.w * 1.05)) * FloorAt.w * FloorFade(q, at) * (0.45 + 0.55 * (1 - down) * (1 - down));
        }

        float3 Place(Point_ v) { return float3(dot(v.x.xyz, v.p) + v.x.w, dot(v.y.xyz, v.p) + v.y.w, dot(v.z.xyz, v.p) + v.z.w); }

        Seen MeshVS(Point_ v)
        {
            Seen o;
            o.p = Place(v);
            float3 a = float3(v.x.x, v.y.x, v.z.x), b = float3(v.x.y, v.y.y, v.z.y), c = float3(v.x.z, v.y.z, v.z.z);
            o.n = cross(b, c) * v.n.x + cross(c, a) * v.n.y + cross(a, b) * v.n.z;
            o.q = v.p * float3(length(a), length(b), length(c));
            o.colour = float4(lerp(v.tint.rgb, v.own.rgb, v.own.a), v.tint.a);
            o.stuff = v.stuff; o.more = v.more; o.chance = v.chance; o.uv = v.uv;
            o.there = v.tint.a >= 0.999 ? float2(1, 1) : float2(v.tint.a > Turn(v.chance.x, Number.x), v.tint.a > Turn(v.chance.y, Number.x));
            float3 p = o.p;
            if (Cut.x == 1) p.z = 2 * Floor.x - p.z;
            o.at = mul(See, float4(p, 1));
            if (Cut.x == 1) o.at.xy += MirrorShake() * o.at.w;
            if (o.there.x + o.there.y == 0) o.at = float4(2, 2, 2, 1);
            return o;
        }

        // ---------------------------------------------------------------- maps: what stands in the way of a light

        struct Mapped { float4 at : SV_Position; float3 colour : TEXCOORD0; float3 on : TEXCOORD1; };
        Mapped MapVS(Point_ v)
        {
            Mapped o;
            float3 p = Place(v);
            o.on = float3(v.uv, p.z);
            o.at = mul(ToMap, float4(p, 1));
            o.at.z = clamp(o.at.z, 0, 1);
            float solid = v.tint.a * (1 - v.more.x * 0.8);
            if (solid < 0.999 && solid <= Turn(v.chance.z, MapNumber.x)) o.at = float4(2, 2, 2, 1);
            o.colour = lerp(v.tint.rgb, v.own.rgb, v.own.a);
            return o;
        }
        float4 MapPS(Mapped i) : SV_Target { return float4(i.colour, 1); }


        // How much of a lamp is seen from a place: 1 all of it, 0 none.
        float Open(Texture2DArray maps, float4x4 to, int layer, float3 p, float wide)
        {
            float4 q = mul(to, float4(p, 1));
            float2 uv = float2(q.x * 0.5 + 0.5, 0.5 - q.y * 0.5);
            float z = saturate(q.z);
            float size, other, layers;
            maps.GetDimensions(size, other, layers);
            float a = Number.x * 2.39996;
            float2 d = float2(cos(a), sin(a)) * wide / size, e = float2(-0.5 * d.x - 0.866 * d.y, 0.866 * d.x - 0.5 * d.y), f = -d - e;
            return (maps.SampleCmpLevelZero(Nearer, float3(uv + d, layer), z) + maps.SampleCmpLevelZero(Nearer, float3(uv + e, layer), z) + maps.SampleCmpLevelZero(Nearer, float3(uv + f, layer), z)) / 3;
        }

        // A place moved off its own surface, so that it does not stand in its own light.
        float3 Off(float3 p, float3 n, float3 way, float size)
        {
            float texel = 2 * Room.w / size, slant = 1 - saturate(dot(n, way));
            return p + n * texel * (1.2 + 2.4 * slant) + way * texel * 0.6;
        }

        float LampOpen(int lamp, float3 p, float3 n) { return Open(LampMaps, LampMap[lamp], lamp, Off(p, n, LampWay[lamp].xyz, Fine.x), 1.6); }

        // A picture of a room or a sky: how bright it is that way, more or less softly.
        float3 RoomLight(float3 way, float level)
        {
            float2 d = float2(way.x * RoundTurn.x + way.y * RoundTurn.y, way.y * RoundTurn.x - way.x * RoundTurn.y);
            return RoomSeen.SampleLevel(Wide_, float2(0.5 + atan2(d.x, d.y) / 6.2831853, 0.5 - asin(clamp(way.z, -1, 1)) / 3.1415927), level).rgb * RoundTurn.z;
        }

        // Light from all round, one way at a time: from the sky where it is open, from what stands there where it is not.
        float3 SkyAt(int k, float3 p, float3 n, out float open)
        {
            float3 d = SkyWay[k].xyz;
            open = Open(SkyMaps, SkyMap[k], k, Off(p, n, d, Fine.y), 2.2);
            float height = saturate((p.z - Floor.x) / max(0.001, Room.w));
            float under = lerp(Sky.w > 0 ? 0.55 : 1.0, 1.0, saturate(height * 2));
            float3 light = d.z > 0 ? Sky.x : lerp(Sky.x, Sky.y * under, smoothstep(0, 0.25, -d.z));
            [branch] if (RoundTurn.w > 0.5)
            {   // The very bright places are the lamp's part; from below comes what the ground throws back.
                float3 round_ = min(RoomLight(d, 4), 1.7) * Sky.x / 0.62;
                light = Sky.w > 0 ? lerp(round_, light, smoothstep(0, 0.25, -d.z)) : round_;
            }
            if (open > 0.99) return light;
            float4 q = mul(SkyMap[k], float4(p, 1));
            float4 c = SkyColours.SampleLevel(Soft, float3(q.x * 0.5 + 0.5, 0.5 - q.y * 0.5, k), 0);
            float3 block = c.rgb / max(0.01, c.a);
            // The side of it that is seen from here faces this way; so much light falls on it.
            float3 on = 0.34 * Sky.x;
            for (int i = 0; i < (int)Number.w; i++) on += LampColour[i].rgb * saturate(dot(-d, LampMid[i].xyz)) * 0.75;
            return lerp(block * on, light, open);
        }

        // ---------------------------------------------------------------- what things are made of

        float Hash(float3 p) { p = frac(p * float3(0.1031, 0.1030, 0.0973)); p += dot(p, p.yxz + 33.33); return frac((p.x + p.y) * p.z); }
        float Noise(float3 p)
        {
            float3 i = floor(p), f = frac(p);
            f = f * f * (3 - 2 * f);
            return lerp(lerp(lerp(Hash(i), Hash(i + float3(1, 0, 0)), f.x), lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y),
                        lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x), lerp(Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
        }
        float Cloudy(float3 p) { return Noise(p) * 0.5 + Noise(p * 2.03 + 7.1) * 0.27 + Noise(p * 4.1 + 3.7) * 0.15 + Noise(p * 8.3 + 1.9) * 0.08; }

        struct Stuff { float3 colour; float rough; float metal; float coat; float3 n; float sheen; };

        Stuff StuffOf(Seen i, float3 n)
        {
            Stuff s;
            s.colour = i.colour.rgb; s.rough = i.stuff.y; s.metal = i.stuff.z; s.coat = i.stuff.w; s.n = n; s.sheen = 0;
            int kind = (int)(i.stuff.x + 0.5);
            float grain = i.more.y;
            if (grain <= 0.01) return s;
            float3 q = i.q;
            [branch] if (kind == 1)
            {   // brushed metal: long fine lines
                float line_ = Noise(float3(q.x * 3, q.y * 90, q.z * 90)) * 0.6 + Noise(float3(q.x * 7, q.y * 210, q.z * 210)) * 0.4;
                s.rough = saturate(s.rough + (line_ - 0.5) * 0.22 * grain);
                s.colour *= 1 + (line_ - 0.5) * 0.12 * grain;
            }
            else if (kind == 6)
            {   // wood: rings round an axis a little off, and fine pores along it
                float2 r = float2(q.y + 1.9, q.z * 0.9 + 2.6) + (float2(Cloudy(q * float3(0.35, 1.1, 1.1)), Cloudy(q * float3(0.35, 1.1, 1.1) + 9)) - 0.5) * 0.55;
                float ring = frac(length(r) * 4.6 + Cloudy(q * float3(0.5, 2, 2)) * 0.5);
                float dark = smoothstep(0.15, 0.95, ring) * (1 - smoothstep(0.95, 1, ring));
                float pore = smoothstep(0.62, 0.8, Noise(float3(q.x * 5, q.y * 60, q.z * 60)));
                s.colour *= lerp(1.12, 0.62, dark * grain) * (1 - pore * 0.16 * grain);
                s.rough = saturate(s.rough + dark * 0.1 + pore * 0.1);
            }
            else if (kind == 7)
            {   // stone: clouds of light and dark, and speckles
                float cloud = Cloudy(q * 2.3), speck = Noise(q * 46);
                s.colour *= lerp(1, 0.72 + cloud * 0.5, grain) * (1 - smoothstep(0.7, 0.86, speck) * 0.34 * grain + smoothstep(0.16, 0.05, speck) * 0.22 * grain);
                float e = 0.02;
                float3 bump = float3(Noise((q + float3(e, 0, 0)) * 22), Noise((q + float3(0, e, 0)) * 22), Noise((q + float3(0, 0, e)) * 22)) - Noise(q * 22);
                s.n = normalize(n - bump * 0.35 * grain);
            }
            else if (kind == 8)
            {   // paper: a little uneven, with fibres
                float f = Noise(q * float3(60, 9, 34)) * 0.5 + Noise(q * float3(11, 70, 40)) * 0.5;
                s.colour *= 1 + (f - 0.5) * 0.12 * grain;
            }
            else if (kind == 9)
            {   // cloth: threads over and under
                float3 a = abs(n);
                float2 w = (a.z > a.x && a.z > a.y ? q.xy : a.x > a.y ? q.yz : q.xz) * 26;
                float over = step(0.5, frac(floor(w.x) * 0.5 + floor(w.y) * 0.5));
                float2 f = frac(w) - 0.5;
                float round_ = over > 0 ? 1 - 3.2 * f.y * f.y : 1 - 3.2 * f.x * f.x;
                s.colour *= lerp(1, 0.62 + 0.46 * saturate(round_), grain);
                s.sheen = 0.5;
            }
            return s;
        }

        // A studio: pale walls, a bright ceiling, a large soft lamp and a long narrow one. What polished things mirror.
        float3 Studio(float3 r, float rough)
        {
            float soft = lerp(0.04, 0.75, rough);
            float3 wall = lerp(float3(0.10, 0.11, 0.13), float3(0.55, 0.57, 0.60), Paper.w), low = lerp(Paper.rgb * 0.7 + 0.03, Paper.rgb * 0.75, Paper.w), top = lerp(float3(0.30, 0.32, 0.36), float3(0.92, 0.94, 0.97), Paper.w);
            float3 c = lerp(low, wall, smoothstep(-soft * 0.6 - 0.02, soft * 0.6 + 0.02, r.z));
            c = lerp(c, top, smoothstep(0.15, 0.95, r.z));
            float3 l = LampMid[0].xyz, x = normalize(cross(l, float3(0, 0, 1)) + float3(1e-4, 0, 0)), y = cross(x, l);
            float f = dot(r, l);
            float2 q = float2(dot(r, x), dot(r, y)) / max(0.05, f);
            float2 e = 1 - smoothstep(float2(0.55, 0.42) - soft * 0.5, float2(0.55, 0.42) + soft * 0.9, abs(q));
            c += LampColour[0].rgb * e.x * e.y * step(0.05, f) * lerp(5.0, 0.8, saturate(rough * 1.3));
            // The narrow one stands at the other side, a little behind.
            float3 m = normalize(float3(-l.x * 1.1 + 0.2, -l.y * 0.35 + 0.35, 0.28)), mx = normalize(cross(m, float3(0, 0, 1))), my = cross(mx, m);
            float g = dot(r, m);
            q = float2(dot(r, mx), dot(r, my)) / max(0.05, g);
            e = 1 - smoothstep(float2(0.10, 0.75) - soft * 0.1, float2(0.10, 0.75) + soft * 0.9, abs(q));
            c += e.x * e.y * step(0.05, g) * lerp(2.2, 0.25, saturate(rough * 1.5));
            return c;
        }

        float Highlight(float3 n, float3 v, float3 l, float rough, float wide)
        {
            float a = saturate(rough * rough + wide * 0.35), nh = saturate(dot(n, normalize(l + v))), nl = saturate(dot(n, l)), nv = saturate(dot(n, v)) + 1e-3;
            a = max(a, 0.012);
            float d = nh * nh * (a * a - 1) + 1, k = a * 0.5;
            return a * a / (d * d) * nl / ((nl * (1 - k) + k) * (nv * (1 - k) + k) * 4);
        }

        float3 Mirrored(float3 p, float3 r, float rough)
        {
            float3 far;
            [branch] if (RoundTurn.w > 0.5)
            {
                far = min(RoomLight(r, rough * 6), 14);
                float soft = lerp(0.04, 0.75, rough);
                if (Sky.w > 0) far = lerp(lerp(Paper.rgb * 0.9 + 0.05 * (1 + r.z) + 0.02, Paper.rgb * 0.75, Paper.w), far, smoothstep(-soft * 0.6 - 0.02, soft * 0.6 + 0.02, r.z));
            }
            else far = Studio(r, rough);
            if (Paper.w < 0.5)
            {
                // On a dark page the ground is dark too. A wide, soft light low at the viewer's side keeps what faces the viewer from going black.
                float2 here = normalize((Eye.xyz - p).xy + float2(1e-4, 0)), to = normalize(r.xy + float2(1e-4, 0));
                float card = smoothstep(0.1, 0.95, dot(here, to)) * smoothstep(-0.85, -0.05, r.z);
                [branch] if (RoundTurn.w > 0.5) far += min(RoomLight(float3(here, 0.05), 5), 1.5) * card * (Sky.w > 0 ? 0.6 * (1 - smoothstep(-0.02, 0.08, r.z)) : 0);
                else far += 0.5 * card * (1 - smoothstep(0.1, 0.7, r.z));
            }
            if (Cut.x == 3)
            {
                // What stands round it: seen from its middle, put right for where on it we are.
                float3 q = p - Cut.yzw;
                float reach = Room.w * 1.6, b = dot(q, r), c = dot(q, q) - reach * reach;
                float3 way = q + r * (-b + sqrt(max(0, b * b - c)));
                // The rougher it is, the wider the part of its surroundings that comes together in one point.
                float level = max(0, 6 + 1.2 * log2(max(rough, 0.02)));
                float4 near = Around.SampleLevel(Soft, way, level);
                if (rough > 0.12)
                {
                    way = normalize(way);
                    float3 side = normalize(cross(way, abs(way.z) < 0.9 ? float3(0, 0, 1) : float3(1, 0, 0))), up = cross(side, way);
                    float wide = exp2(level) / 256;
                    near = near * 0.28 + 0.18 * (Around.SampleLevel(Soft, way + (side + up) * wide, level) + Around.SampleLevel(Soft, way + (side - up) * wide, level) + Around.SampleLevel(Soft, way - (side + up) * wide, level) + Around.SampleLevel(Soft, way - (side - up) * wide, level));
                }
                far = far * (1 - near.a) + near.rgb;
            }
            return far;
        }

        float3 Encoded(float3 c) { return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(max(c, 0.0031308), 1 / 2.4) - 0.055; }
        float Bright(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

        // ---------------------------------------------------------------- light on a surface

        float3 Shade(Seen i, Stuff s, float3 n, float3 v, out float tone)
        {
            int look = (int)Number.z;
            if (look == 3) { s.colour = lerp(float3(0.80, 0.745, 0.67), s.colour, 0.10); s.rough = 0.95; s.metal = 0; s.coat = 0; }
            float3 lit = 0, shine = 0, f0 = lerp(0.04, s.colour, s.metal);
            tone = 0;
            float nv = saturate(dot(s.n, v));
            for (int k = 0; k < (int)Number.w; k++)
            {
                float nl = dot(s.n, LampWay[k].xyz), face = dot(n, LampWay[k].xyz);
                if (nl <= 0 || face <= 0) continue;
                float open = LampOpen(k, i.p, n) * smoothstep(0, 0.06, face);
                if (open <= 0) continue;
                lit += LampColour[k].rgb * (nl * open);
                tone += nl * open * Bright(LampColour[k].rgb);
                float3 l = LampMid[k].xyz, h = normalize(l + v);
                float fh = pow(1 - saturate(dot(v, h)), 5);
                shine += LampColour[k].rgb * LampColour[k].w * open * (Highlight(s.n, v, l, s.rough, LampMid[k].w) * (f0 + (1 - f0) * fh) * (1 - s.rough * 0.35) + s.coat * Highlight(s.n, v, l, 0.16, LampMid[k].w) * (0.04 + 0.96 * fh));
            }
            float3 round_ = 0;
            float free = 0, all = 0;
            [unroll] for (int j = 0; j < SKIES; j++)
            {
                float c = dot(s.n, SkyWay[j].xyz);
                if (c <= 0) continue;
                float open;
                round_ += SkyAt(j, i.p, n, open) * (c * SkyWay[j].w);
                free += open * c; all += c;
            }
            if (look == 6) return s.colour * tone;    // even steps are made of the lamps' light alone
            float air = all > 0 ? free / all : 1;
            lit += round_ + Sky.z * (0.35 + 0.65 * nv);
            tone += Bright(round_) + Sky.z;
            float3 c = s.colour * (1 - s.metal) * lit;
            if (s.sheen > 0) c += s.colour * s.sheen * pow(1 - nv, 3) * (0.3 + 0.5 * tone);
            // What it mirrors.
            float3 r = reflect(-v, s.n);
            float edge = pow(1 - nv, 5);
            float3 f = f0 + (max(1 - s.rough, f0) - f0) * edge;
            c += Mirrored(i.p, r, s.rough) * f * lerp(0.35, 1, air) * (1 - s.rough * 0.55) + s.coat * (0.04 + 0.96 * edge) * Mirrored(i.p, r, 0.14) * lerp(0.35, 1, air) * 0.8;
            c += shine;
            return c;
        }

        

        // Pencil lines: closer and crossed where it is darker. On the paper, not on the thing, so that they stay calm.
        float Hatch(float2 at, float tone, float3 n)
        {
            at /= Ink.w;
            float wave = (Noise(float3(at * 0.012, 1)) - 0.5) * 7;
            float mark = 0;
            float2 d = normalize(float2(1, 0.85));
            float s = dot(at, d) + wave, press = 0.72 + 0.5 * Noise(float3(at * 0.05, 5));
            float w = saturate((0.94 - tone) * 0.75);
            mark = max(mark, step(abs(frac(s / 8.5) - 0.5) * 2, w * 0.62) * press);
            if (tone < 0.55) { s = dot(at, float2(-d.y, d.x)) - wave; mark = max(mark, step(abs(frac(s / 9.5) - 0.5) * 2, saturate((0.58 - tone) * 1.05)) * press); }
            if (tone < 0.24) { s = at.y + wave; mark = max(mark, step(abs(frac(s / 9) - 0.5) * 2, saturate((0.3 - tone) * 1.2)) * press); }
            return saturate(mark);
        }

        float4 Finish(Seen i, float3 own, float3 c, float tone, float3 n, float3 v)
        {
            int look = (int)Number.z;
            if (look == 6)
            {   // as in a cartoon: shadow, half light and light, each even; a crisp bright spot, and a light rim
                float t = tone / max(0.2, Bright(LampColour[0].rgb)), nv = saturate(dot(n, v));
                float step_ = 0.44 + 0.30 * smoothstep(0.05, 0.09, t) + 0.30 * smoothstep(0.50, 0.54, t);
                c = own * step_ * lerp(float3(0.78, 0.86, 1.18), 1, saturate((step_ - 0.44) / 0.5));
                float spot = dot(n, normalize(LampMid[0].xyz + v)), gloss = saturate(1.25 - i.stuff.y * 1.3);
                c = lerp(c, 1.1, smoothstep(0.975, 0.980, spot) * gloss * step(0.09, t) * 0.8);
                c += (own * 0.5 + 0.05) * smoothstep(0.72, 0.76, 1 - nv) * smoothstep(0.05, 0.09, t) * 0.6;
            }
            if (look == 2)
            {   // three even tones
                float t = tone < 0.42 ? 0.50 : tone < 0.80 ? 0.76 : 1.0;
                c = own * t;
            }
            else if (look == 4)
            {   // blue paper, a little lighter or darker by where a face looks
                float t = 0.5 + 0.5 * dot(n, normalize(float3(-0.35, -0.55, 0.75)));
                c = Paper.rgb * lerp(0.72, 1.5, t) + own * 0.02;
            }
            else if (look == 5)
            {
                float mark = Hatch(i.at.xy, tone / 1.05, n);
                float3 wash = lerp(Paper.rgb, own, 0.30) * lerp(0.92, 1.0, saturate(tone));
                c = lerp(wash, lerp(Ink.rgb, own * 0.35, 0.25), mark * 0.78);
            }
            c += own * i.more.z * (0.10 + 0.35 * pow(1 - saturate(dot(n, v)), 2));
            c = lerp(c, Paper.rgb, i.more.w * 0.72);
            return float4(min(c, 6), 1);
        }

        // Only whether something is there: how near it is, is written by itself.
        void TherePS(Seen i)
        {
            bool front = dot(i.n, Eye.xyz - i.p) >= 0;
            if ((front ? i.there.x : i.there.y) < 0.5) discard;
            if (Cut.x == 1 && i.p.z < Floor.x) discard;
        }

        float4 MeshPS(Seen i) : SV_Target
        {
            float3 v = normalize(Eye.xyz - i.p), n = normalize(i.n);
            bool front = dot(n, v) >= 0;
            if ((front ? i.there.x : i.there.y) < 0.5) discard;
            if (Cut.x == 1 && i.p.z < Floor.x) discard;
            if (!front) n = -n;
            float4 c;
            if (i.chance.w > 0.95) c = float4(i.colour.rgb, 1);
            else
            {
                float tone;
                Stuff s = StuffOf(i, n);
                float3 lit = Shade(i, s, n, v, tone);
                c = Finish(i, i.colour.rgb, lit, tone, n, v);
                // A cut face is seen evenly, also in its darkest corner.
                if (Number.z < 3.5) c.rgb = lerp(c.rgb, i.colour.rgb * c.a, i.chance.w * (1 - i.more.w));
            }
            if (Cut.x == 1) c *= MirrorShare(i.p, i.at.xy) * i.colour.a;
            return c;
        }

        // Everything seen all round a thing that mirrors: simple light is enough for it.
        float4 AroundPS(Seen i) : SV_Target
        {
            float3 v = normalize(Eye.xyz - i.p), n = normalize(i.n);
            if (dot(n, v) < 0) n = -n;
            float3 lit = Sky.x * (0.45 + 0.3 * n.z);
            for (int k = 0; k < (int)Number.w; k++) { float nl = dot(n, LampMid[k].xyz); if (nl > 0) lit += LampColour[k].rgb * nl * LampOpen(k, i.p, n); }
            return float4(i.colour.rgb * lit * i.colour.a, i.colour.a);
        }

        // ---------------------------------------------------------------- glass and water: what is behind, bent and tinted

        float Grain(float2 at) { return frac(52.9829189 * frac(dot(floor(at), float2(0.06711056, 0.00583715)))); }

        float4 Glassy(Seen i, float3 n, float3 v)
        {
            float nv = saturate(dot(n, v)), edge = pow(1 - nv, 5), frost = saturate((i.stuff.y - 0.1) * 4);
            // The way on through it, and where that comes out on the picture.
            float3 way = refract(-v, n, 1 / 1.45);
            float thick = Room.w * 0.45 * (0.35 + 0.65 * nv);
            float4 q = mul(See, float4(i.p + way * thick, 1));
            float2 uv = float2(q.x / q.w * 0.5 + 0.5, 0.5 - q.y / q.w * 0.5);
            float4 under;
            [branch] if (frost > 0)
            {   // Rough glass scatters what is behind it: every pass looks at another place near by, in a picture that is soft already.
                float turn = Number.x * 2.39996 + Grain(i.at.xy) * 6.2831853, wide = i.stuff.y * 58 * Ink.w;
                uv += float2(cos(turn), sin(turn)) * sqrt(frac(0.5 + Number.x * 0.618034)) * wide * Size.zw;
                under = Under.SampleLevel(Soft, uv, log2(max(1, wide * 0.32)));
            }
            else under = Under.SampleLevel(Soft, uv, 0);
            float3 tint = lerp(1, i.colour.rgb, (1 - nv * 0.75) * 0.85);
            float hold = lerp(0.10, 0.42, 1 - nv);                       // the glass itself, more of it where it is seen from the side
            float3 r = reflect(-v, n);

            float3 lamp = 0, haze = 0;
            for (int k = 0; k < (int)Number.w; k++)
            {
                lamp += LampColour[k].rgb * LampColour[k].w * Highlight(n, v, LampMid[k].xyz, max(0.05, i.stuff.y), LampMid[k].w) * lerp(0.5, 0.8, frost);
                haze += LampColour[k].rgb * saturate(dot(n, LampMid[k].xyz) * 0.6 + 0.4) * 0.8;
            }
            float f = (0.04 + 0.96 * edge) * (1 - frost * 0.5);
            // Its rough face is lit itself: a pale veil.
            float veil = frost * lerp(0.36, 0.62, 1 - nv);
            float3 c = under.rgb * tint * (1 - f) * (1 - hold * 0.5) * (1 - veil) + i.colour.rgb * veil * (haze + Sky.x) + i.colour.rgb * hold * 0.42 * (Sky.x + 0.3) * (1 - frost) + Mirrored(i.p, r, max(0.03, i.stuff.y * step(0.1, i.stuff.y))) * f + lamp;
            float a = lerp(under.a, 1, saturate(hold * 0.6 + f + Bright(lamp) + veil * 0.9));
            c += i.colour.rgb * i.more.z * 0.15;
            return float4(lerp(c, Paper.rgb * a, i.more.w * 0.72), a);
        }

        float4 GlassPS(Seen i) : SV_Target
        {
            float3 v = normalize(Eye.xyz - i.p), n = normalize(i.n);
            return Glassy(i, dot(n, v) >= 0 ? n : -n, v);
        }

        // ---------------------------------------------------------------- everything thrown down on the ground, along many ways

        struct Fell { float4 at : SV_Position; float3 colour : TEXCOORD0; float h : TEXCOORD1; nointerpolation uint way : TEXCOORD2; float3 on : TEXCOORD3; };

        Fell FallVS(Point_ v, uint copy : SV_InstanceID)
        {
            Fell o;
            o.way = copy % 4;
            float k = MapNumber.x + o.way, r = sqrt((k + 0.5) / MapNumber.y), a = k * 2.399963;
            // Ways from all round; or, for a lamp, ways to the points of its disc.
            float3 d = float3(r * cos(a), r * sin(a), sqrt(1 - r * r)), p = Place(v);
            if (ToMap[3].x > 0.5) d = normalize(ToMap[0].xyz + ToMap[1].xyz * (r * cos(a)) + ToMap[2].xyz * (r * sin(a)));
            float up = max(0, p.z - Floor.x);
            o.on = float3(v.uv, p.z);
            float2 q = p.xy - d.xy * (up / max(0.05, d.z));
            o.at = float4((q - MapBox.xy) / MapBox.zw, 0.5, 1);
            // Each way lies a little beside the others, so that their edges are smooth.
            o.at.xy += (float2(frac(k * 0.7548777), frac(k * 0.5698403)) - 0.5) * 2 / Fine.z;
            o.h = up / (Room.w * 2.2);
            o.colour = lerp(v.tint.rgb, v.own.rgb, v.own.a);
            float solid = v.tint.a * (1 - v.more.x * 0.8);
            if (solid < 0.999 && solid <= Turn(v.chance.z, k)) o.at = float4(2, 2, 2, 1);
            return o;
        }
        void FallPS(Fell i, out float4 most : SV_Target0, out float4 colour : SV_Target1)
        {
            most = 0;
            float value = 1 - 0.95 * saturate(i.h);
            most = float4(i.way == 0, i.way == 1, i.way == 2, i.way == 3) * value;
            colour = float4(i.colour, 1) / 64;
        }
        struct Whole2 { float4 at : SV_Position; float2 uv : TEXCOORD0; };
        float4 FallAddPS(Whole2 i) : SV_Target
        {
            float4 v = Under.Load(int3(i.at.xy, 0)), on = step(0.01, v), h = saturate((1 - v) / 0.95) * on;
            float lamp = ToMap[3].x;
            if (lamp > 0.5) return float4(lamp == 1, lamp == 2, lamp == 3, lamp == 4) * dot(on, 1) / MapNumber.y;
            return float4(dot(on, 1), dot(h, 1), 0, 0) / MapNumber.y;
        }

        // ---------------------------------------------------------------- the floor: only its shadows are seen

        struct Floored { float4 at : SV_Position; float3 p : TEXCOORD0; };
        Floored FloorVS(uint id : SV_VertexID)
        {
            Floored o;
            uint k = id / 3, c = id % 3;
            float a = (k + (c == 2 ? 1 : 0)) * 6.2831853 / 64;
            o.p = float3(FloorAt.xy + (c == 0 ? float2(0, 0) : float2(cos(a), sin(a)) * Floor.y * 1.001), Floor.x);
            o.at = mul(See, float4(o.p, 1));
            return o;
        }

        // The soft shade and the glow of the ground: worked out once for each picture, and only read when the floor is drawn.
        float4 FloorSoftPS(Whole2 i) : SV_Target
        {
            float2 uv = i.uv;
            float corner = 0;
            float3 glow = 0;
            // The further away what hides the sky is, the softer its shade; every pass looks at another place near by.
            float2 rough_ = Fallen.SampleLevel(Soft, uv, 2).rg;
            float high = rough_.r > 0.001 ? rough_.g / rough_.r * 2.2 * Room.w : 0;
            float wide = clamp(high * 0.28, 0, Room.w * 0.45) / (Room.w * Fine.w) * 0.5;      // in shares of the map
            float level = max(0, log2(max(1, wide * Fine.z)) - 1.6);
            float4 c = 0;
            [unroll] for (int j = 0; j < 12; j++)
            {
                float a = j * 2.39996;
                float2 near = uv + float2(cos(a), sin(a)) * sqrt((j + 0.5) / 12) * wide;
                corner += Fallen.SampleLevel(Soft, near, level).r / 12;
                if (j % 3 == 0) c += FallenColour.SampleLevel(Soft, near, level + 1.5);
            }
            if (c.a > 1e-4) glow = c.rgb / c.a * corner * (0.30 * Sky.x + 0.35 * Bright(LampColour[0].rgb));
            return float4(glow, corner);
        }

        float4 FloorPS(Floored i) : SV_Target
        {
            float3 n = float3(0, 0, 1);
            float fade = FloorFade(i.p.xy, i.at.xy);
            if (fade <= 0.001) discard;
            int look = (int)Number.z;
            float4 strong = 0;
            for (int k = 0; k < (int)Number.w; k++) strong[k] = Bright(LampColour[k].rgb) * saturate(LampMid[k].z * 1.4);
            float2 g = (i.p.xy - FallBox.xy) / FallBox.zw;
            float4 fallen = FallenLamps.SampleLevel(Soft, float2(g.x * 0.5 + 0.5, 0.5 - g.y * 0.5), 0) * step(max(abs(g.x), abs(g.y)), 0.995);
            float dark = dot(strong, fallen) / max(0.05, dot(strong, 1));
            float corner = 0;
            float3 glow = 0;
            [branch] if (look != 2 && look != 4)
            {
                float2 q = (i.p.xy - Room.xy) / (Room.w * Fine.w), uv = float2(q.x * 0.5 + 0.5, 0.5 - q.y * 0.5);
                float4 soft = FallenColour.SampleLevel(Soft, uv, 0) * (1 - smoothstep(0.86, 1.0, max(abs(q.x), abs(q.y))));
                glow = soft.rgb; corner = soft.a;
            }
            // What the lamp and what the sky does not reach: together never quite black.
            float shade = (1 - (1 - dark * 0.52) * (1 - corner * 0.60)) * Floor.z * fade;
            float4 c = 0;
            if (look == 2) shade = dark * 0.26 * Floor.z * fade;
            if (look == 4) shade = 0;
            if (look == 5)
            {
                float mark = Hatch(i.at.xy, 1 - saturate(dark * 0.55 + corner * 0.35) * 1.05, n);
                c = float4(Ink.rgb, 1) * mark * 0.5 * fade * step(0.03, dark + corner);
                shade = 0;
            }
            // In the dark a pool of light lies on it, so that the shadow is seen.
            float away = length(i.p.xy - Room.xy) / Room.w;
            float pool = Paper.w > 0.5 || look >= 4 ? 0 : 0.10 * fade * exp(-1.4 * away * away);
            c += float4(lerp(Paper.rgb, 1, 0.55), 1) * pool;
            shade = saturate(shade);
            if (look == 6) shade = smoothstep(0.30, 0.42, dark) * 0.30 * Floor.z * fade;    // an even shadow with a clear edge
            c = float4(glow * 0.26 * fade * Floor.z, 0) * (look <= 1 || look == 3 ? 1 : 0) * shade + c * (1 - shade) + float4(0, 0, 0, shade);
            if (Floor.w > 0)
            {
                // As wide as a thin line should be, smooth at its edges; where the squares get too small, only a faint tone is left.
                float2 e = abs(frac(i.p.xy / Floor.w - 0.5) - 0.5) * Floor.w, one = max(fwidth(i.p.xy), 1e-6), half_ = one * 0.75 * Ink.w;
                float2 on = saturate((half_ + one * 0.5 - e) / one) * saturate(half_ * 2 / one);
                on *= saturate(Floor.w / one * 0.12);
                float line_ = max(on.x, on.y) * 0.34 * fade;
                c = c * (1 - line_) + float4(Ink.rgb, 1) * line_;
            }
            return c;
        }

        // ---------------------------------------------------------------- lines, as wide everywhere as they should be

        struct Stroke
        {
            float4 a : FROM0; float4 b : TO0;        // its ends; w: how wide (pixels), how long one dash and its gap are (0: none)
            float4 colour : TINT0;                    // w: how strong
            float4 along : ALONG0;                    // how far along the whole line its ends are; how strong it is where it is hidden; its own number
        };
        struct Stroked { float4 at : SV_Position; nointerpolation float4 colour : TEXCOORD0; float2 s : TEXCOORD1; nointerpolation float2 dash : TEXCOORD2; float3 p : TEXCOORD3; };

        Stroked StrokeVS(Stroke v, uint id : SV_VertexID, uint copy : SV_InstanceID)
        {
            Stroked o;
            static const float2 corner[6] = { float2(0, -1), float2(1, -1), float2(1, 1), float2(0, -1), float2(1, 1), float2(0, 1) };
            float2 c = corner[id];
            float3 pa = v.a.xyz, pb = v.b.xyz;
            pa += (Eye.xyz - pa) * 0.0035; pb += (Eye.xyz - pb) * 0.0035;   // a little nearer, so that the surface it lies on does not hide it
            if (Cut.x == 1) { pa.z = 2 * Floor.x - pa.z; pb.z = 2 * Floor.x - pb.z; }
            float4 a = mul(See, float4(pa, 1)), b = mul(See, float4(pb, 1));
            a.w = max(a.w, 0.001); b.w = max(b.w, 0.001);
            float2 sa = a.xy / a.w * Size.xy * 0.5, sb = b.xy / b.w * Size.xy * 0.5, d = sb - sa;
            float far = length(d);
            d = far > 1e-4 ? d / far : float2(1, 0);
            float wide = v.a.w * Ink.w * 0.5;
            float2 side = float2(-d.y, d.x);
            float4 at = c.x < 0.5 ? a : b;
            float2 off = side * c.y * wide + d * (c.x < 0.5 ? -1 : 1) * wide * 0.55;
            if ((int)Number.z == 5)
            {   // by hand: each stroke bends a little, and it is drawn more than once
                float turn = Number.x * 3 / max(1, Number.y);
                float again = floor(turn), s = c.x < 0.5 ? v.along.x : v.along.y;
                off += (float2(Noise(float3(s * 2.1, v.along.w * 3.7, again * 11)), Noise(float3(s * 2.1, v.along.w * 3.7 + 40, again * 11))) - 0.5) * 3.8 * Ink.w;
            }
            at.xy += off / (Size.xy * 0.5) * at.w;
            if (Cut.x == 1) at.xy += MirrorShake() * at.w;
            o.at = at;
            o.p = c.x < 0.5 ? v.a.xyz : v.b.xyz;
            o.colour = v.colour;
            o.s = float2(c.x < 0.5 ? v.along.x : v.along.y, v.along.z);
            o.dash = float2(v.b.w, 0);
            return o;
        }

        float4 StrokePS(Stroked i) : SV_Target
        {
            if (i.dash.x > 0 && frac(i.s.x / i.dash.x) > 0.56) discard;
            float a = i.colour.a;
            if (Cut.x == 1) a *= MirrorShare(i.p, i.at.xy);
            return float4(i.colour.rgb, 1) * a;
        }

        // What lies behind something: weaker, and dashed.
        float4 BehindPS(Stroked i) : SV_Target
        {
            float a = i.colour.a * i.s.y;
            if (a <= 0.003 || abs(i.dash.x) > 1e-6 && frac(i.s.x / abs(i.dash.x)) > 0.56) discard;
            return float4(i.colour.rgb, 1) * a;
        }

        // ---------------------------------------------------------------- adding the passes up

        struct Whole { float4 at : SV_Position; float2 uv : TEXCOORD0; };
        Whole WholeVS(uint id : SV_VertexID)
        {
            Whole o;
            o.uv = float2((id << 1) & 2, id & 2);
            o.at = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1);
            return o;
        }
        float4 AddPS(Whole i) : SV_Target
        {
            int3 at = int3(i.at.xy, 0);
            return (First.Load(at) + Second.Load(at) + Third.Load(at) + Fourth.Load(at)) / Number.y;
        }

        // What is brighter than white paper, in half the size: it shines beyond its edges.
        float4 BrightPS(Whole i) : SV_Target
        {
            float3 all = 0;
            [unroll] for (int k = 0; k < 4; k++)
            {
                float4 c = Under.Load(int3((int2)i.at.xy * 2 + int2(k & 1, k >> 1), 0));
                float most = max(c.r, max(c.g, c.b));
                all += c.rgb * saturate((most - 1.02) / max(most, 0.001)) * 0.25;
            }
            return float4(min(all, 4), 1);
        }

        float3 Halo(float2 uv)
        {
            static const float much[7] = { 0, 0.10, 0.16, 0.22, 0.24, 0.18, 0.10 };
            float3 c = 0;
            // As wide in a small preview as in a large picture.
            float larger = log2(max(Ink.w, 0.02));
            [unroll] for (int k = 1; k < 7; k++)
            {
                float level = clamp(k + larger, 0, 10);
                float2 one = Size.zw * 2 * exp2(level);
                float3 s = First.SampleLevel(Soft, uv, level).rgb * 4;
                s += (First.SampleLevel(Soft, uv + one * float2(1, 0), level).rgb + First.SampleLevel(Soft, uv - one * float2(1, 0), level).rgb + First.SampleLevel(Soft, uv + one * float2(0, 1), level).rgb + First.SampleLevel(Soft, uv - one * float2(0, 1), level).rgb) * 2;
                s += First.SampleLevel(Soft, uv + one, level).rgb + First.SampleLevel(Soft, uv - one, level).rgb + First.SampleLevel(Soft, uv + one * float2(1, -1), level).rgb + First.SampleLevel(Soft, uv + one * float2(-1, 1), level).rgb;
                c += s / 16 * much[k];
            }
            return c;
        }

        float4 LastPS(Whole i) : SV_Target
        {
            float4 c = Under.Load(int3(i.at.xy, 0));
            [branch] if (Accent.w > 0)
            {
                // Light over what is there; on light paper it is a breath of its colour, for paper cannot get brighter.
                float3 h = Halo(i.uv) * Accent.w * lerp(1.5, 1.2, Paper.w);
                float most = max(h.r, max(h.g, h.b)), over = 1 - exp(-most);
                h *= over / max(most, 1e-5);
                c = float4(c.rgb + h * (1 - c.a * 0.35), 1 - (1 - c.a) * (1 - over * lerp(0.75, 0.92, Paper.w)));
            }
            // What comes too near for the picture goes out softly at its edges.
            float4 side = float4(i.at.xy, Size.xy - i.at.xy) / max(Sides, 0.001);
            c *= smoothstep(0, 1, min(min(side.x, side.y), min(side.z, side.w)));
            float a = saturate(c.a);
            if (a < 0.0015) return 0;
            float3 rgb = max(0, c.rgb / a);
            [branch] if (Accent.w > 0)
            {
                // What gives light keeps its colour: it does not turn yellow or cyan because one part of it is full.
                float full = max(rgb.r, max(rgb.g, rgb.b)), high = min(full, 0.78) + 0.22 * (1 - exp(-max(0, full - 0.78) / 0.6));
                rgb = lerp(rgb * (high / max(full, 0.00001)), high, 0.12 * (1 - exp(-max(0, full - 1))));
            }
            else
            {   // Very bright light runs softly up to white.
                float3 over = max(0, rgb - 0.78);
                rgb = min(rgb, 0.78) + 0.22 * (1 - exp(-over / 0.22));
            }
            rgb = Encoded(rgb);
            // Less than one step of brightness, spread so that slow changes have no bands.
            float speck = (frac(52.9829189 * frac(dot(floor(i.at.xy), float2(0.06711056, 0.00583715)))) - 0.5) / 255;
            return float4(min(saturate(rgb + speck) * a, a), a);
        }
        """;

    private static readonly Dictionary<string, Lazy<byte[]>> Built = new();

    /// <summary>One of the shaders above, built once in a run.</summary>
    public static byte[] Of(string entry)
    {
        Lazy<byte[]> one;
        lock (Built)
            if (!Built.TryGetValue(entry, out one!))
                Built[entry] = one = new(() => Graphics3D.Build(Dressing.Contains(entry) ? Shared + Dress + Entries : Shared, entry, entry.EndsWith("VS", StringComparison.Ordinal) ? "vs_5_0" : "ps_5_0", entry));
        return one.Value;
    }

    /// <summary>Those that every picture needs, and those for surfaces with pictures, patterns and more: they are built when they are first asked for.</summary>
    public static readonly string[] All = { "MeshVS", "MeshPS", "AroundPS", "GlassPS", "MapVS", "MapPS", "FloorVS", "FloorPS", "FloorSoftPS", "StrokeVS", "StrokePS", "BehindPS", "WholeVS", "AddPS", "LastPS", "FallVS", "FallPS", "FallAddPS", "TherePS" };
    public static readonly string[] Dressing = { "DressedPS", "DressedTherePS", "DressedGlassPS", "DressedMapPS", "DressedFallPS", "BrightPS" };
}
