using System.Runtime.InteropServices;
using System.Text;

namespace ClickTrail.Windows;

/// <summary>What the computer's graphics said when something could not be done.</summary>
internal sealed class GraphicsException(string what, int result) : Exception($"{what} (0x{result:X8})")
{
    public int Result { get; } = result;
}

/// <summary>Something the graphics hold (a texture, a shader), let go of once.</summary>
internal sealed unsafe class Held : SafeHandle
{
    public Held(void* thing) : base(IntPtr.Zero, true) => SetHandle((IntPtr)thing);
    public override bool IsInvalid => handle == IntPtr.Zero;
    public void* P => (void*)handle;
    protected override bool ReleaseHandle() { ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)handle)[2])((void*)handle); return true; }
}

/// <summary>A picture the graphics draw into or read from: the texture, and the ways it is looked at.</summary>
internal sealed class Target : IDisposable
{
    public required Held Texture { get; init; }
    public Held? Seen { get; init; }
    /// <summary>To draw colours into (or depths), one for each layer.</summary>
    public Held[] Drawn { get; init; } = Array.Empty<Held>();
    public int Width { get; init; }
    public int Height { get; init; }
    public void Dispose() { foreach (var d in Drawn) d.Dispose(); Seen?.Dispose(); Texture.Dispose(); }
}

/// <summary>
/// The few things of the system's graphics (its version 11) that the 3D painter needs, asked for directly: a device, textures,
/// buffers, shaders and how they are put together. Everything is called through the interface's own table of functions, by
/// its number there. Shaders are built in one place (<see cref="Build"/>), which also reads what is wrong with them, so
/// others can be added later. One thread at a time may use a device.
/// </summary>
internal sealed unsafe class Graphics3D : IDisposable
{
    // ------------------------------------------------------------------ the system's own functions

    [DllImport("d3d11.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int D3D11CreateDevice(void* adapter, int driver, void* software, uint flags, int* levels, uint levelCount, uint version, void** device, int* level, void** context);

    [DllImport("d3dcompiler_47.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int D3DCompile(byte* source, nuint size, [MarshalAs(UnmanagedType.LPStr)] string? name, void* defines, void* include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint effects, void** code, void** errors);

    private readonly Held _device, _context;
    /// <summary>The processor draws instead of the computer's graphics.</summary>
    public bool Software { get; }

    private void* D => _device.P;
    private void* C => _context.P;
    private static void* Slot(void* thing, int number) => (*(void***)thing)[number];

    private static void Check(int result, string what)
    {
        if (result < 0) throw new GraphicsException(what, result);
    }

    /// <summary>A device: the computer's graphics, or (<paramref name="software"/>) the system's own, which draws the same with the processor.</summary>
    public Graphics3D(bool software)
    {
        const int Hardware = 1, Processor = 5;
        int level = 0xb000, got;
        void* device, context;
        Check(D3D11CreateDevice(null, software ? Processor : Hardware, null, 0x20, &level, 1, 7, &device, &got, &context), software ? "The system's software graphics could not be started" : "The computer's graphics could not be started");
        (_device, _context, Software) = (new Held(device), new Held(context), software);
    }

    /// <summary>The graphics were reset or taken away; a new device is needed.</summary>
    public bool Lost => ((delegate* unmanaged[Stdcall]<void*, int>)Slot(D, 39))(D) < 0;

    // ------------------------------------------------------------------ textures

    public const int Rgba32F = 2, Rgba16F = 10, Rgba8 = 28, R32Typeless = 39, Depth32 = 40, R32F = 41, Bgra8 = 87;

    private Held Texture(uint w, uint h, uint mips, uint layers, uint format, uint usage, uint bind, uint cpu, uint misc)
    {
        var d = stackalloc uint[11] { w, h, mips, layers, format, 1, 0, usage, bind, cpu, misc };
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, void*, void**, int>)Slot(D, 5))(D, d, null, &made), $"A texture of {w} x {h} could not be made");
        return new Held(made);
    }

    /// <summary>A texture that is drawn into and read afterwards. With several layers it is a list of pictures; a cube has six.</summary>
    public Target Colours(int w, int h, int format, int layers = 1, bool cube = false, bool mips = false)
    {
        uint levels = mips ? 0u : 1u;
        var texture = Texture((uint)w, (uint)h, levels, (uint)layers, (uint)format, 0, 0x28, 0, (cube ? 4u : 0) | (mips ? 1u : 0));
        var drawn = new Held[layers];
        var view = stackalloc uint[5] { (uint)format, layers > 1 ? 5u : 4u, 0, 0, 1 };
        for (int i = 0; i < layers; i++)
        {
            view[3] = (uint)i;
            void* made;
            Check(((delegate* unmanaged[Stdcall]<void*, void*, uint*, void**, int>)Slot(D, 9))(D, texture.P, view, &made), "A texture to draw into could not be made");
            drawn[i] = new Held(made);
        }
        return new Target { Texture = texture, Seen = Seen(texture, format, layers, cube, mips), Drawn = drawn, Width = w, Height = h };
    }

    /// <summary>Depths: how far away the nearest thing is at each point. Read as numbers when <paramref name="read"/>.</summary>
    public Target Depths(int w, int h, int layers = 1, bool read = false)
    {
        var texture = Texture((uint)w, (uint)h, 1, (uint)layers, R32Typeless, 0, 0x40u | (read ? 8u : 0), 0, 0);
        var drawn = new Held[layers];
        var view = stackalloc uint[6] { Depth32, layers > 1 ? 4u : 3u, 0, 0, 0, 1 };
        for (int i = 0; i < layers; i++)
        {
            view[4] = (uint)i;
            void* made;
            Check(((delegate* unmanaged[Stdcall]<void*, void*, uint*, void**, int>)Slot(D, 10))(D, texture.P, view, &made), "A texture for depths could not be made");
            drawn[i] = new Held(made);
        }
        return new Target { Texture = texture, Seen = read ? Seen(texture, R32F, layers, false, false) : null, Drawn = drawn, Width = w, Height = h };
    }

    /// <summary>A picture from its points, with smaller and smaller copies of itself (made by the graphics), so that it stays calm far away.</summary>
    /// <param name="smaller">Without them it can be filled again with <see cref="Again"/>.</param>
    public Target Picture(int w, int h, int format, ReadOnlySpan<byte> points, int one, bool smaller = true)
    {
        if (!smaller)
        {
            var plain = Texture((uint)w, (uint)h, 1, 1, (uint)format, 0, 8, 0, 0);
            Put(plain, 0, points, w * one);
            return new Target { Texture = plain, Seen = Seen(plain, format, 1, false, false), Width = w, Height = h };
        }
        var texture = Texture((uint)w, (uint)h, 0, 1, (uint)format, 0, 0x28, 0, 1);
        Put(texture, 0, points, w * one);
        var seen = Seen(texture, format, 1, false, true);
        Smaller(seen);
        return new Target { Texture = texture, Seen = seen, Width = w, Height = h };
    }

    public void Again(Target picture, ReadOnlySpan<byte> points, int one) => Put(picture.Texture, 0, points, picture.Width * one);

    /// <summary>A picture whose smaller copies are given as well: each half as wide and as high as the one before.</summary>
    public Target Levels(int format, int one, IReadOnlyList<(int W, int H, float[] Points)> levels)
    {
        var texture = Texture((uint)levels[0].W, (uint)levels[0].H, (uint)levels.Count, 1, (uint)format, 0, 8, 0, 0);
        for (int k = 0; k < levels.Count; k++)
        {
            var half = new Half[levels[k].W * levels[k].H * 4];
            for (int i = 0, o = 0; i < levels[k].Points.Length; i += 3, o += 4) (half[o], half[o + 1], half[o + 2], half[o + 3]) = ((Half)levels[k].Points[i], (Half)levels[k].Points[i + 1], (Half)levels[k].Points[i + 2], (Half)1f);
            Put(texture, k, MemoryMarshal.AsBytes<Half>(half), levels[k].W * one);
        }
        return new Target { Texture = texture, Seen = Seen(texture, format, 1, false, true), Width = levels[0].W, Height = levels[0].H };
    }

    private void Put(Held texture, int level, ReadOnlySpan<byte> points, int row)
    {
        fixed (byte* p = points) ((delegate* unmanaged[Stdcall]<void*, void*, uint, void*, void*, uint, uint, void>)Slot(C, 48))(C, texture.P, (uint)level, null, p, (uint)row, 0);
    }

    /// <summary>Copies a part of one texture into the same place of another.</summary>
    public void CopyPart(Held to, Held from, int left, int top, int right, int bottom)
    {
        if (right <= left || bottom <= top) return;
        var box = stackalloc uint[6] { (uint)left, (uint)top, 0, (uint)right, (uint)bottom, 1 };
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, uint, void*, uint, uint*, void>)Slot(C, 46))(C, to.P, 0, (uint)left, (uint)top, 0, from.P, 0, box);
    }

    private Held Seen(Held texture, int format, int layers, bool cube, bool mips)
    {
        uint all = mips ? uint.MaxValue : 1;
        var view = stackalloc uint[6] { (uint)format, cube ? 9u : layers > 1 ? 5u : 4u, 0, all, 0, (uint)layers };
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, void*, uint*, void**, int>)Slot(D, 7))(D, texture.P, view, &made), "A texture to read from could not be made");
        return new Held(made);
    }

    /// <summary>A texture the program can read: what was drawn is copied into it.</summary>
    public Held Staging(int w, int h, int format) => Texture((uint)w, (uint)h, 1, 1, (uint)format, 3, 0, 0x20000, 0);

    /// <summary>Copies what was drawn and reads it: four bytes a point.</summary>
    public void Read(Held staging, Held from, int w, int h, byte[] into)
    {
        ((delegate* unmanaged[Stdcall]<void*, void*, void*, void>)Slot(C, 47))(C, staging.P, from.P);
        Mapped map;
        Check(((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, Mapped*, int>)Slot(C, 14))(C, staging.P, 0, 1, 0, &map), "What was drawn could not be read back");
        for (int y = 0; y < h; y++) new ReadOnlySpan<byte>((byte*)map.Data + y * (long)map.Row, w * 4).CopyTo(into.AsSpan(y * w * 4));
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Slot(C, 15))(C, staging.P, 0);
    }

    private struct Mapped { public void* Data; public uint Row, Depth; }

    // ------------------------------------------------------------------ buffers

    /// <summary>A block of numbers for the shaders, a list of points (1) or of their numbers (2); written anew each frame when it changes.</summary>
    public Held Buffer(int bytes, uint bind, void* data = null, bool changes = false)
    {
        var d = stackalloc uint[6] { (uint)bytes, changes ? 2u : 1u, bind, changes ? 0x10000u : 0, 0, 0 };
        var first = stackalloc void*[2] { data, null };
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, void**, void**, int>)Slot(D, 3))(D, d, data is null ? null : first, &made), $"A buffer of {bytes} bytes could not be made");
        return new Held(made);
    }

    /// <summary>One whose numbers are written anew while it is used.</summary>
    public Held Changing(int bytes, uint bind) => Buffer(bytes, bind, null, changes: true);

    public Held Buffer<T>(ReadOnlySpan<T> data, uint bind) where T : unmanaged
    {
        fixed (T* p = data) return Buffer(data.Length * sizeof(T), bind, p);
    }

    public void Write<T>(Held buffer, ReadOnlySpan<T> data) where T : unmanaged
    {
        Mapped map;
        Check(((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, Mapped*, int>)Slot(C, 14))(C, buffer.P, 0, 4, 0, &map), "A buffer could not be written");
        data.CopyTo(new Span<T>(map.Data, data.Length));
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Slot(C, 15))(C, buffer.P, 0);
    }

    // ------------------------------------------------------------------ shaders

    /// <summary>A shader built from its text. What is wrong with it is said with its line, as the compiler said it.</summary>
    public static byte[] Build(string text, string entry, string target, string name)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        void* code = null, errors = null;
        int result;
        const uint RowsFirst = 1 << 3, Best = 1 << 15;
        fixed (byte* p = bytes) result = D3DCompile(p, (nuint)bytes.Length, name, null, null, entry, target, RowsFirst | Best, 0, &code, &errors);
        using var said = new Held(errors);
        using var made = new Held(code);
        if (result < 0) throw new GraphicsException($"The shader \"{name}\" could not be built: {(said.IsInvalid ? "no reason was given" : Encoding.UTF8.GetString(Bytes(errors)).Trim('\0', '\n', ' '))}", result);
        return Bytes(code).ToArray();
    }

    private static ReadOnlySpan<byte> Bytes(void* blob) =>
        new(((delegate* unmanaged[Stdcall]<void*, void*>)Slot(blob, 3))(blob), (int)((delegate* unmanaged[Stdcall]<void*, nuint>)Slot(blob, 4))(blob));

    public Held VertexShader(byte[] code) => Shader(12, code);
    public Held PixelShader(byte[] code) => Shader(15, code);

    private Held Shader(int slot, byte[] code)
    {
        void* made;
        fixed (byte* p = code) Check(((delegate* unmanaged[Stdcall]<void*, void*, nuint, void*, void**, int>)Slot(D, slot))(D, p, (nuint)code.Length, null, &made), "A shader could not be made");
        return new Held(made);
    }

    /// <summary>What a point of a mesh is made of: for each part its name in the shader, how many numbers it has (4 bytes each), and whether it belongs to a whole copy of the mesh.</summary>
    public Held Layout(byte[] code, params (string Name, int Index, int Numbers, bool Copy)[] parts) => Layout(code, 1, parts);

    /// <param name="each">How many times each copy is drawn before the next one comes.</param>
    public Held Layout(byte[] code, int each, (string Name, int Index, int Numbers, bool Copy)[] parts)
    {
        var d = stackalloc Element[parts.Length];
        var names = new List<IntPtr>();
        uint at = 0, copyAt = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            var (name, index, numbers, copy) = parts[i];
            var text = Marshal.StringToHGlobalAnsi(name);
            names.Add(text);
            d[i] = new Element { Name = (void*)text, Index = (uint)index, Format = numbers switch { 1 => 41u, 2 => 16u, 3 => 6u, _ => 2u }, Slot = copy ? 1u : 0, Offset = copy ? copyAt : at, Class = copy ? 1u : 0, Step = copy ? (uint)each : 0 };
            if (copy) copyAt += (uint)numbers * 4; else at += (uint)numbers * 4;
        }
        void* made;
        int result;
        fixed (byte* p = code) result = ((delegate* unmanaged[Stdcall]<void*, Element*, uint, void*, nuint, void**, int>)Slot(D, 11))(D, d, (uint)parts.Length, p, (nuint)code.Length, &made);
        foreach (var n in names) Marshal.FreeHGlobal(n);
        Check(result, "The points' layout does not fit the shader");
        return new Held(made);
    }

    private struct Element { public void* Name; public uint Index, Format, Slot, Offset, Class, Step; }

    // ------------------------------------------------------------------ how things are put together

    /// <summary>
    /// How what is drawn goes over what is there: it takes its place, lies over it (colours that count their own clearness),
    /// or is added. Most: the larger number stays in the first target, and the second one adds. Under: it goes behind what is there.
    /// </summary>
    public enum Mix { Replace, Over, Add, Most, Under }

    public Held Blend(Mix mix, bool colours = true)
    {
        var d = stackalloc uint[66];
        new Span<uint>(d, 66).Clear();
        for (int i = 0; i < 8; i++)
        {
            uint* t = d + 2 + i * 8;
            (t[0], t[1], t[2], t[3], t[4], t[5], t[6]) = (mix == Mix.Replace ? 0u : 1u, 2u, mix == Mix.Over ? 6u : mix == Mix.Add ? 2u : 1u, 1u, 2u, mix == Mix.Over ? 6u : mix == Mix.Add ? 2u : 1u, 1u);
            *(byte*)(t + 7) = colours ? (byte)15 : (byte)0;
            if (mix == Mix.Under) (t[1], t[2], t[4], t[5]) = (8u, 2u, 8u, 2u);
            if (mix != Mix.Most) continue;
            (t[2], t[3], t[5], t[6]) = i == 0 ? (2u, 5u, 2u, 5u) : (2u, 1u, 2u, 1u);
            d[1] = 1;
        }
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, void**, int>)Slot(D, 20))(D, d, &made), "A way of mixing could not be made");
        return new Held(made);
    }

    /// <summary>What is seen: the nearer (2: less, 4: less or as near), the hidden (5: further), or everything (0); and whether it hides what comes later.</summary>
    public Held DepthRule(uint compare, bool write)
    {
        var d = stackalloc uint[13] { compare == 0 ? 0u : 1u, write ? 1u : 0u, compare == 0 ? 8u : compare, 0, 0xFFFF, 1, 1, 1, 8, 1, 1, 1, 8 };
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, void**, int>)Slot(D, 21))(D, d, &made), "A rule for depths could not be made");
        return new Held(made);
    }

    /// <param name="cull">1: both sides are drawn; 2: only the backs; 3: only the fronts.</param>
    /// <param name="within">Only what <see cref="Within"/> names is drawn.</param>
    public Held Raster(uint cull, int bias = 0, float slope = 0, bool clip = true, bool within = false)
    {
        var d = stackalloc uint[10] { 3, cull, 1, (uint)bias, 0, BitConverter.SingleToUInt32Bits(slope), clip ? 1u : 0, within ? 1u : 0, 0, 0 };
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, void**, int>)Slot(D, 22))(D, d, &made), "A way of filling could not be made");
        return new Held(made);
    }

    /// <summary>How a texture is read: smoothly, or compared with a depth; outside it, its edge goes on or (compared) all is lit.</summary>
    public Held Sampler(bool compare)
    {
        var d = stackalloc uint[13];
        new Span<uint>(d, 13).Clear();
        uint one = BitConverter.SingleToUInt32Bits(1), most = BitConverter.SingleToUInt32Bits(float.MaxValue);
        (d[0], d[1], d[2], d[3], d[5], d[6]) = (compare ? 0x94u : 0x15u, compare ? 4u : 3u, compare ? 4u : 3u, compare ? 4u : 3u, 1, compare ? 4u : 8u);
        (d[7], d[8], d[9], d[10], d[12]) = (one, one, one, one, most);
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, void**, int>)Slot(D, 23))(D, d, &made), "A way of reading textures could not be made");
        return new Held(made);
    }

    /// <summary>How pictures on things are read: again and again (or, <paramref name="round"/>, only across), and sharp also when they are seen from the side.</summary>
    public Held Repeating(bool round)
    {
        var d = stackalloc uint[13];
        new Span<uint>(d, 13).Clear();
        (d[0], d[1], d[2], d[3]) = (round ? 0x15u : 0x55u, 1, round ? 3u : 1u, 1);
        // Each picture is drawn many times a little beside: the next larger copy can be used without a flicker.
        (d[4], d[5], d[6], d[12]) = (BitConverter.SingleToUInt32Bits(round ? 0 : -0.7f), round ? 1u : 8u, 8, BitConverter.SingleToUInt32Bits(float.MaxValue));
        void* made;
        Check(((delegate* unmanaged[Stdcall]<void*, uint*, void**, int>)Slot(D, 23))(D, d, &made), "A way of reading textures could not be made");
        return new Held(made);
    }

    // ------------------------------------------------------------------ drawing

    public void Clear(Held target, float r, float g, float b, float a)
    {
        var c = stackalloc float[4] { r, g, b, a };
        ((delegate* unmanaged[Stdcall]<void*, void*, float*, void>)Slot(C, 50))(C, target.P, c);
    }

    public void ClearDepth(Held depth, float to = 1) => ((delegate* unmanaged[Stdcall]<void*, void*, uint, float, byte, void>)Slot(C, 53))(C, depth.P, 1, to, 0);

    /// <summary>What is drawn into, and all of it.</summary>
    public void Into(Held? colour, Held? depth, int w, int h, Held? second = null)
    {
        var views = stackalloc void*[2] { colour is null ? null : colour.P, second is null ? null : second.P };
        ((delegate* unmanaged[Stdcall]<void*, uint, void**, void*, void>)Slot(C, 33))(C, colour is null ? 0u : second is null ? 1u : 2u, views, depth is null ? null : depth.P);
        var port = stackalloc float[6] { 0, 0, w, h, 0, 1 };
        ((delegate* unmanaged[Stdcall]<void*, uint, float*, void>)Slot(C, 44))(C, 1, port);
    }

    /// <summary>The part of a picture that is drawn by the ways of filling that ask for it.</summary>
    public void Within(int left, int top, int right, int bottom)
    {
        var r = stackalloc int[4] { left, top, right, bottom };
        ((delegate* unmanaged[Stdcall]<void*, uint, int*, void>)Slot(C, 45))(C, 1, r);
    }

    public void Rules(Held blend, Held depth, Held raster)
    {
        ((delegate* unmanaged[Stdcall]<void*, void*, float*, uint, void>)Slot(C, 35))(C, blend.P, null, uint.MaxValue);
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Slot(C, 36))(C, depth.P, 0);
        ((delegate* unmanaged[Stdcall]<void*, void*, void>)Slot(C, 43))(C, raster.P);
    }

    public void Use(Held vertex, Held? pixel)
    {
        ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)Slot(C, 11))(C, vertex.P, null, 0);
        ((delegate* unmanaged[Stdcall]<void*, void*, void**, uint, void>)Slot(C, 9))(C, pixel is null ? null : pixel.P, null, 0);
    }

    public void Numbers(int slot, Held buffer)
    {
        void* b = buffer.P;
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Slot(C, 7))(C, (uint)slot, 1, &b);
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Slot(C, 16))(C, (uint)slot, 1, &b);
    }

    public void Textures(int slot, params Held?[] seen)
    {
        var views = stackalloc void*[seen.Length];
        for (int i = 0; i < seen.Length; i++) views[i] = seen[i] is { } s ? s.P : null;
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Slot(C, 8))(C, (uint)slot, (uint)seen.Length, views);
    }

    public void Samplers(params Held[] samplers)
    {
        var list = stackalloc void*[samplers.Length];
        for (int i = 0; i < samplers.Length; i++) list[i] = samplers[i].P;
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Slot(C, 10))(C, 0, (uint)samplers.Length, list);
    }

    /// <summary>Where the points come from, and the copies of the mesh.</summary>
    public void Points(Held? layout, Held? points, int stride, Held? copies = null, int copyStride = 0, Held? numbers = null)
    {
        ((delegate* unmanaged[Stdcall]<void*, void*, void>)Slot(C, 17))(C, layout is null ? null : layout.P);
        ((delegate* unmanaged[Stdcall]<void*, uint, void>)Slot(C, 24))(C, 4);
        var buffers = stackalloc void*[2] { points is null ? null : points.P, copies is null ? null : copies.P };
        var strides = stackalloc uint[2] { (uint)stride, (uint)copyStride };
        var offsets = stackalloc uint[2] { 0, 0 };
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, uint*, uint*, void>)Slot(C, 18))(C, 0, 2, buffers, strides, offsets);
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, void>)Slot(C, 19))(C, numbers is null ? null : numbers.P, 42, 0);
    }

    /// <summary>Copies of a mesh, from the numbers of its points.</summary>
    public void Draw(int numbers, int copies, int firstCopy) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, uint, int, uint, void>)Slot(C, 20))(C, (uint)numbers, (uint)copies, 0, 0, (uint)firstCopy);

    /// <summary>Points that the shader works out itself.</summary>
    public void DrawPlain(int points, int copies = 1, int firstCopy = 0) =>
        ((delegate* unmanaged[Stdcall]<void*, uint, uint, uint, uint, void>)Slot(C, 21))(C, (uint)points, (uint)copies, 0, (uint)firstCopy);

    public void Copy(Held to, Held from) => ((delegate* unmanaged[Stdcall]<void*, void*, void*, void>)Slot(C, 47))(C, to.P, from.P);
    public void Smaller(Held seen) => ((delegate* unmanaged[Stdcall]<void*, void*, void>)Slot(C, 54))(C, seen.P);

    /// <summary>Hands on what was asked for so far, so that the graphics get it in small pieces.</summary>
    public void Now() => ((delegate* unmanaged[Stdcall]<void*, void>)Slot(C, 111))(C);

    /// <summary>Lets go of everything that was set, so nothing is held on to by the device.</summary>
    public void Rest() => ((delegate* unmanaged[Stdcall]<void*, void>)Slot(C, 110))(C);

    public void Dispose()
    {
        if (!_context.IsClosed)
        {
            Rest();
            ((delegate* unmanaged[Stdcall]<void*, void>)Slot(C, 111))(C);
        }
        _context.Dispose();
        _device.Dispose();
    }
}
