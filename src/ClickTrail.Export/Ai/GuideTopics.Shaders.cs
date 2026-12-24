using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>The page about shader files: the small contract between ClickTrail and a file of the author's own.</summary>
public static partial class GuideTopics
{
    private static string Shaders() => $$"""
        # Shader files of your own

        A shader is a small program that works out the colour of each point of a picture, on the graphics card. ClickTrail takes it from a text
        file (.hlsl, written in HLSL) with one of these functions, or all of them:

        - float4 Surface(float2 at): the surface of a 3D shape. "shader": "own.hlsl" on a shape of a solid scene.
        - float4 Effect(float2 at): the picture, changed. { "type": "adjust", "effect": "shader", "shader": "own.hlsl" } in "elements".
        - float4 Change(float2 at): one scene on its way into the next. "transition": "shader", "transitionShader": "own.hlsl".

        at goes from (0, 0), upper left, to (1, 1), lower right; on a shape it is the place where a picture would lie. What comes back is a colour
        as on the screen (red, green, blue, 0 to 1) and how solid it is (1). A function may give float3: then it is solid.

        ## A file that works

        ```hlsl
        {{ShaderFile.Sample.TrimEnd()}}
        ```

        ## Its values

        Numbers at the top of the file can be set from the video: float, float2, float3, float4, int and bool, up to {{ShaderFile.MostValues}}. A comment behind one says its limits
        ("0 to 5: how fast") or that it is a "colour". "shader" is the file, or { "file": "own.hlsl", "values": { "Speed": 2, "Second": "#FFAA00" },
        "pictures": ["map.png"] }: a colour is "#RRGGBB" or a name such as "accent".
        They can move. On a shape: a step { "set": { "ball": { "Speed": 3 } } }. In an effect they are its settings: "settings": { "Speed": 2 } and
        "moves": [{ "at": 2, "seconds": 1, "settings": { "Speed": 4 } }]; "Second.r" is one number of several. An effect's "value" is how much of it is mixed in.

        ## What it is given

        Always: Time (seconds since the scene began; in a change, since the change began), Size (of the picture, in points), Unit (how many points one
        point of a full HD picture is here: use it for sizes, so that a preview looks like the video), Paper, Ink, Accent (the video's colours) and
        Color (the shape's or the element's own). Image1(at), Image2(at), Image3(at) read its pictures, again and again beyond 1. Noise(p) is soft
        chance from 0 to 1 (p is two or three numbers), Chance(p) hard chance, Turned(p, degrees) turns a place about (0, 0).
        In Surface: Place (where on the shape, in its own measure, z up) and Normal (which way it faces). It may set Glow (the colour of light it
        gives, float3), Rough and Metal (0 to 1) and Height (its bumps, in the measure of Place). Light and shadow come from the scene.
        In Effect: Picture(at) is what is on the screen so far. In Change: Before(at) and After(at) are the two scenes and Share goes from 0 to 1;
        show Before at 0 and After at 1.

        ## What is checked, and what to know

        ClickTrail video check builds each file and draws a small picture with it before anything is rendered. What cannot be built is said with its
        line and why. All loops of a point together may take {{ShaderFile.MostRounds:N0}} rounds: one that goes on is stopped and named with its line, so it cannot keep the
        computer busy for ever. One that takes longer than a frame is shown for is told, with how long; one that takes longer than {{4}} seconds for a
        picture is not used. #include, and textures or buffers of the file's own, are not taken: its pictures are its "pictures".
        The same file makes the same picture in every render on one computer. Another graphics card may round the last digit of a number
        another way; that is hardly seen, but chance made of very large numbers (frac(sin(x) * 43758)) can look different there: use Chance or Noise.
        Holes that a Surface leaves (less than 1) still throw a full shadow. A computer without usable graphics draws the video without its shaders,
        and the render says so.
        The file goes with the video: collect and relink know it, and a problem report never holds what is in it.
        """;
}
