using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The built-in presenter: an expressive ballpoint pen with arms and legs, modelled and lit in real 3D by ClickTrail
/// itself (no picture files). A <see cref="PresenterPose"/> sets its face (eyebrows, eyes, pupils, a smile or a frown,
/// an open mouth, blush, a sweat drop, a wink) and what it does (thirty actions from waving to walking); on top of
/// that it talks with the voice, blinks and breathes. One frame at a time is rendered to a transparent bitmap on the
/// calling (STA) thread.
/// </summary>
internal sealed class Mascot3D
{
    private readonly Viewport3D _viewport;
    // The whole pen.
    private readonly ScaleTransform3D _squash = new(1, 1, 1, 0, -1.9, 0);
    private readonly AxisAngleRotation3D _sway = new(new Vector3D(0, 0, 1), 0);
    private readonly AxisAngleRotation3D _pitch = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _turn = new(new Vector3D(0, 1, 0), 0);
    private readonly TranslateTransform3D _move = new(0, 0, 0);
    // The face.
    private readonly ScaleTransform3D _leftEye = new(1, 1, 1, -0.17, 0.62, 0.45);
    private readonly ScaleTransform3D _rightEye = new(1, 1, 1, 0.17, 0.62, 0.45);
    private readonly ScaleTransform3D _pupils = new(1, 1, 1, 0, 0.6, 0.45);
    private readonly TranslateTransform3D _look = new(0, 0, 0);
    private readonly TranslateTransform3D _browsUp = new(0, 0, 0);
    private readonly AxisAngleRotation3D _leftBrow = new(new Vector3D(0, 0, 1), 0);
    private readonly AxisAngleRotation3D _rightBrow = new(new Vector3D(0, 0, 1), 0);
    private readonly ScaleTransform3D _mouthOpen = new(1, 1, 1, 0, 0.12, 0.43);
    private readonly ScaleTransform3D _smile = new(1, 1, 1, 0, 0.19, 0.43);
    private readonly SolidColorBrush _blush = new(Color.FromArgb(0, 0xFF, 0x7A, 0x90));
    private readonly ScaleTransform3D _sweat = new(0, 0, 0, 0.42, 0.85, 0.2);
    // Arms (raised sideways about Z at the shoulders, then brought to the front around the barrel) and legs (about X, at the hips).
    private readonly AxisAngleRotation3D _leftArm = new(new Vector3D(0, 0, 1), 0), _leftArmFront = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _rightArm = new(new Vector3D(0, 0, 1), 0), _rightArmFront = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _leftLeg = new(new Vector3D(1, 0, 0), 0), _rightLeg = new(new Vector3D(1, 0, 0), 0);
    private RenderTargetBitmap? _target;

    private const double Radius = 0.42, ShoulderY = -0.15, HipY = -1.0;

    /// <param name="gloves">The colours of its left and right hand; white when not given.</param>
    public Mascot3D(Color barrel, Color accent, string? label = null, (Color Left, Color Right)? gloves = null)
    {
        var dark = Color.FromRgb(0x1F, 0x22, 0x2A);
        var metal = Color.FromRgb(0xC9, 0xCF, 0xD8);
        var pen = new Model3DGroup();

        // Barrel, grip, clicker, clip, a coloured band and the metal writing tip.
        pen.Children.Add(Part(Cylinder(32), barrel, 0.6, new Vector3D(Radius, 2.2, Radius), new Vector3D(0, 0.1, 0)));
        pen.Children.Add(Part(Cylinder(32), Darker(barrel, 0.65), 0.3, new Vector3D(Radius * 1.04, 0.45, Radius * 1.04), new Vector3D(0, -0.78, 0)));
        pen.Children.Add(Part(Sphere(28, 16), barrel, 0.6, new Vector3D(Radius, 0.14, Radius), new Vector3D(0, 1.2, 0)));
        pen.Children.Add(Part(Cylinder(20), metal, 0.9, new Vector3D(0.2, 0.3, 0.2), new Vector3D(0, 1.38, 0)));
        pen.Children.Add(Part(Sphere(16, 10), metal, 0.9, new Vector3D(0.2, 0.06, 0.2), new Vector3D(0, 1.53, 0)));
        pen.Children.Add(Part(Box(0.12, 1.3, 0.06), metal, 0.9, new Vector3D(1, 1, 1), new Vector3D(0, 0.75, -0.47)));
        pen.Children.Add(Part(Cone(32), metal, 0.9, new Vector3D(Radius * 1.04, 0.55, Radius * 1.04), new Vector3D(0, -1.28, 0)));
        pen.Children.Add(Part(Sphere(12, 8), dark, 1.0, new Vector3D(0.05, 0.05, 0.05), new Vector3D(0, -1.56, 0)));
        pen.Children.Add(Part(Cylinder(32), accent, 0.4, new Vector3D(Radius * 1.02, 0.06, Radius * 1.02), new Vector3D(0, 0.98, 0)));


        // Eyes (each can blink or wink), pupils that look around and grow or shrink.
        var pupils = new Model3DGroup();
        var pupilTransform = new Transform3DGroup();
        pupilTransform.Children.Add(_pupils);
        pupilTransform.Children.Add(_look);
        pupils.Transform = pupilTransform;
        foreach (var (x, eyeScale) in new[] { (-0.17, _leftEye), (0.17, _rightEye) })
        {
            var eye = new Model3DGroup { Transform = eyeScale };
            eye.Children.Add(Part(Sphere(20, 14), Colors.White, 0.9, new Vector3D(0.15, 0.19, 0.08), new Vector3D(x, 0.62, 0.38)));
            pen.Children.Add(eye);
            pupils.Children.Add(Part(Sphere(16, 10), dark, 1.0, new Vector3D(0.075, 0.095, 0.04), new Vector3D(x, 0.6, 0.45)));
            pupils.Children.Add(Part(Sphere(8, 6), Colors.White, 1.0, new Vector3D(0.022, 0.022, 0.015), new Vector3D(x + 0.03, 0.64, 0.49)));
        }
        pen.Children.Add(pupils);

        // Eyebrows (rise and tilt), blush, a sweat drop, a smile or frown, and an open mouth.
        var brows = new Model3DGroup { Transform = _browsUp };
        brows.Children.Add(Brow(-0.17, _leftBrow, dark));
        brows.Children.Add(Brow(0.17, _rightBrow, dark));
        pen.Children.Add(brows);
        var blush = new DiffuseMaterial(_blush);
        foreach (double x in new[] { -0.27, 0.27 })
        {
            var t = new Transform3DGroup();
            t.Children.Add(new ScaleTransform3D(0.08, 0.04, 0.02));
            t.Children.Add(new TranslateTransform3D(x, 0.35, 0.4));
            pen.Children.Add(new GeometryModel3D(Sphere(12, 8), blush) { Transform = t });
        }
        var drop = new Model3DGroup { Transform = _sweat };
        drop.Children.Add(Part(Sphere(12, 10), Color.FromRgb(0x7D, 0xC8, 0xFF), 1.0, new Vector3D(0.05, 0.08, 0.04), new Vector3D(0.42, 0.85, 0.2)));
        pen.Children.Add(drop);
        var smile = new Model3DGroup { Transform = _smile };
        for (int i = 0; i <= 6; i++)
        {
            double a = Math.PI * (0.15 + 0.7 * i / 6.0);
            smile.Children.Add(Part(Sphere(8, 6), dark, 0.2, new Vector3D(0.035, 0.035, 0.03), new Vector3D(Math.Cos(a) * 0.17, 0.24 - Math.Sin(a) * 0.1, 0.415)));
        }
        pen.Children.Add(smile);
        var mouth = new Model3DGroup { Transform = _mouthOpen };
        mouth.Children.Add(Part(Sphere(20, 12), Color.FromRgb(0x5A, 0x16, 0x1E), 0.4, new Vector3D(0.13, 0.09, 0.04), new Vector3D(0, 0.12, 0.41)));
        mouth.Children.Add(Part(Sphere(14, 8), Color.FromRgb(0xF2, 0x6D, 0x7D), 0.3, new Vector3D(0.07, 0.035, 0.03), new Vector3D(0, 0.07, 0.43)));
        pen.Children.Add(mouth);

        // Arms with round white gloves, legs with shoes.
        pen.Children.Add(Limb(_leftArm, _leftArmFront, new Point3D(-Radius, ShoulderY, 0), new Vector3D(-0.55, -0.55, 0.12), barrel, gloves?.Left ?? Colors.White, glove: true));
        pen.Children.Add(Limb(_rightArm, _rightArmFront, new Point3D(Radius, ShoulderY, 0), new Vector3D(0.55, -0.55, 0.12), barrel, gloves?.Right ?? Colors.White, glove: true));
        pen.Children.Add(Limb(_leftLeg, null, new Point3D(-0.2, HipY, 0), new Vector3D(-0.05, -0.85, 0), dark, Darker(accent, 0.8), glove: false));
        pen.Children.Add(Limb(_rightLeg, null, new Point3D(0.2, HipY, 0), new Vector3D(0.05, -0.85, 0), dark, Darker(accent, 0.8), glove: false));
        // Last, so its see-through parts never hide what is behind them.
        if (Label(label) is { } printed) pen.Children.Add(printed);

        var whole = new Transform3DGroup();
        whole.Children.Add(_squash);
        whole.Children.Add(new RotateTransform3D(_pitch, 0, -1.9, 0));
        whole.Children.Add(new RotateTransform3D(_sway, 0, -1.9, 0));
        whole.Children.Add(new RotateTransform3D(_turn));
        whole.Children.Add(_move);
        pen.Transform = whole;

        var scene = new Model3DGroup();
        scene.Children.Add(pen);
        scene.Children.Add(new AmbientLight(Color.FromRgb(0x6C, 0x6C, 0x74)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(0xB8, 0xB2, 0xA8), new Vector3D(-0.5, -0.35, -1)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(0x44, 0x4C, 0x66), new Vector3D(0.9, 0.3, -0.4)));

        _viewport = new Viewport3D
        {
            // Framed so the pen fills the picture with room above for raised arms and jumps.
            Camera = new PerspectiveCamera(new Point3D(0, -0.05, 6.3), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 40),
            ClipToBounds = false,
        };
        _viewport.Children.Add(new ModelVisual3D { Content = scene });
    }

    /// <summary>
    /// Renders one frame. <paramref name="speaking"/> is the voice's loudness now (0 to 1); <paramref name="hop"/> adds a
    /// scene-change hop (0 to 1); <paramref name="mouth"/>, when known, is the shape of the sound being said (rest, mbp,
    /// a, e, o, u, fv, l), which the mouth takes instead of opening with the loudness.
    /// </summary>
    public BitmapSource Render(int size, double time, double speaking, double hop, PresenterPose pose, string? mouth = null, FaceMove? filmed = null, FaceFilm? film = null)
    {
        var f = pose.Face;
        // Moved by a film of a face, it does nothing of its own accord with what follows the film.
        double own = filmed is { } seen ? Math.Clamp(seen.Seen, 0, 1) : 0, still = film?.Follows("head") == true ? 1 - own : 1;
        var face = filmed is { } move && film is not null ? move.For(film) : FaceMove.None;
        double e = 0.5 + f.Energy;                      // how big movements are
        double beat = Math.Abs(Math.Sin(time * 9.5));   // syllable rhythm
        double t = pose.ActionTime;
        double idle = 1 - Math.Min(1, speaking * 2);

        // Defaults: breathing, gentle sway, arms at rest, talking with the voice.
        double sway = idle * Math.Sin(time * 1.2) * 3 * e + speaking * Math.Sin(time * 3.1) * 5 * e;
        double turn = idle * Math.Sin(time * 0.5) * 14 * e + speaking * Math.Sin(time * 1.7) * 6;
        double pitch = 0, lift = Math.Sin(time * 2.1) * 0.025 + hop * 0.3 + speaking * 0.05 * beat * e, shiftX = 0;
        double stretch = 1 + speaking * 0.05 * Math.Sin(time * 9.5) * e + hop * 0.08;
        double la = -8 - idle * 3 * Math.Sin(time * 1.4), ra = 8 + idle * 3 * Math.Sin(time * 1.4 + 0.5);
        // Raised by more than about 125 degrees, a hand would be inside the barrel.
        double laf = 0, raf = 0, ll = 0, rl = 0;
        double lookX = idle * Math.Sin(time * 0.5) * 0.03, lookY = 0;

        switch (pose.Action)
        {
            case PresenterAction.Talk:
                la -= speaking * (16 + 20 * Math.Sin(time * 4.3)) * e;
                ra += speaking * (16 + 20 * Math.Sin(time * 3.7 + 1)) * e;
                break;
            case PresenterAction.Wave:
                ra = t < 2.2 ? 102 + 22 * Math.Sin(t * 14) : ra; raf = 10; turn = 10;
                break;
            case PresenterAction.PointLeft:
                la = -85; laf = 10; turn = -22; lookX = -0.04;
                break;
            case PresenterAction.PointRight:
                ra = 85; raf = 10; turn = 22; lookX = 0.04;
                break;
            case PresenterAction.PointUp:
                ra = 118 + 5 * Math.Sin(t * 6); lookY = 0.03; lift += 0.04 * Math.Abs(Math.Sin(t * 3));
                break;
            case PresenterAction.ThumbsUp:
                ra = 95 + 10 * Math.Sin(t * 8); raf = 35; turn = 12;
                break;
            case PresenterAction.Clap:
                la = -35; ra = 35; laf = raf = 80 - 16 * Math.Abs(Math.Sin(t * 10));
                break;
            case PresenterAction.Jump:
                if (t < 0.7) { lift += 0.36 * Math.Sin(Math.PI * t / 0.7); la = -118; ra = 118; ll = -20; rl = 20; stretch = 1.05; }
                break;
            case PresenterAction.Spin:
                if (t < 0.9) turn = 360 * VideoPlan.Ease(t / 0.9);
                la = -40; ra = 40;
                break;
            case PresenterAction.Walk:
                double step = Math.Sin(pose.WalkPhase * Math.PI);
                ll = 28 * step; rl = -28 * step; laf = 16 * step; raf = -16 * step;
                lift += 0.07 * Math.Abs(step); turn = pose.Facing * 55; sway = pose.Facing * -4;
                break;
            case PresenterAction.Nod:
                if (t < 1.4) pitch = 9 * Math.Sin(t * 9) * e;
                break;
            case PresenterAction.ShakeHead:
                if (t < 1.4) turn = 18 * Math.Sin(t * 11);
                break;
            case PresenterAction.Shrug:
                la = -60; ra = 60; laf = raf = 25; lift += 0.05; stretch = 0.95;
                break;
            case PresenterAction.Think:
                ra = 48; raf = 70; turn = -10; lookX = 0.035; lookY = 0.04; sway = -6;
                break;
            case PresenterAction.Celebrate:
                la = -112 - 10 * Math.Sin(t * 12); ra = 112 + 10 * Math.Sin(t * 12 + 1); lift += 0.25 * Math.Abs(Math.Sin(t * 6)); rl = 15 * Math.Sin(t * 12);
                break;
            case PresenterAction.Bow:
                pitch = t < 1.4 ? 32 * Math.Sin(Math.PI * Math.Min(1, t / 1.4)) : 0; la = -20; ra = 20; laf = raf = 30;
                break;
            case PresenterAction.Dance:
                sway = 16 * Math.Sin(t * 6); la = -60 - 50 * Math.Max(0, Math.Sin(t * 6)); ra = 60 + 50 * Math.Max(0, -Math.Sin(t * 6));
                ll = 18 * Math.Sin(t * 6); rl = -18 * Math.Sin(t * 6); lift += 0.06 * Math.Abs(Math.Sin(t * 6));
                break;
            case PresenterAction.Peek:
                sway = 22; shiftX = 0.25; lookX = 0.045;
                break;
            case PresenterAction.LeanIn:
                pitch = 14; stretch = 1.04; laf = raf = 20; la = -30; ra = 30;
                break;
            case PresenterAction.Facepalm:
                ra = 120; raf = 68; pitch = 10; lookY = -0.03;
                break;
            case PresenterAction.ScratchHead:
                ra = 118 + 6 * Math.Sin(t * 16); raf = 20; sway = 6; lookY = 0.03;
                break;
            case PresenterAction.Write:
                sway = 24 + 5 * Math.Sin(t * 10); shiftX = 0.08 * Math.Sin(t * 5); la = -40; ra = 30;
                break;
            case PresenterAction.Stretch:
                la = -122; ra = 122; stretch = 1.12; lift += 0.05;
                break;
            case PresenterAction.Cheer:
                la = -85 - 37 * Math.Max(0, Math.Sin(t * 8)); ra = 85 + 37 * Math.Max(0, -Math.Sin(t * 8)); lift += 0.08 * Math.Abs(Math.Sin(t * 8));
                break;
            case PresenterAction.LookAround:
                turn = 35 * Math.Sin(t * 1.6); lookX = 0.045 * Math.Sin(t * 1.6);
                break;
            case PresenterAction.TapFoot:
                rl = 16 * Math.Abs(Math.Sin(t * 8)); la = -25; ra = 25;
                break;
            case PresenterAction.Hop:
                if (t < 0.45) lift += 0.35 * Math.Sin(Math.PI * t / 0.45);
                la = -45; ra = 45;
                break;
            case PresenterAction.Salute:
                ra = t < 1.8 ? 118 : ra; raf = t < 1.8 ? 35 : 0; pitch = -4;
                break;
            case PresenterAction.Present:
                ra = 65; raf = 25; la = -20; turn = 16;
                break;
        }
        // At the right of the frame each gesture is done with the other hand and to the other side. One that names its side
        // stays as it is, and so do the word on the barrel and a filmed face: those would be the wrong way round.
        if (pose.Mirrored && pose.Action is not (PresenterAction.PointLeft or PresenterAction.PointRight or PresenterAction.Walk))
        {
            (la, ra, laf, raf, ll, rl) = (-ra, -la, raf, laf, rl, ll);
            (sway, turn, shiftX, lookX) = (-sway, -turn, -shiftX, -lookX);
        }

        // Body. A pen is all head: it is turned, tilted and nodded as a whole, as the filmed head is.
        _squash.ScaleY = stretch;
        _squash.ScaleX = _squash.ScaleZ = 1 / Math.Sqrt(stretch);
        _pitch.Angle = pitch + own * Math.Clamp(face.Nod, -30, 30) * 0.7;
        _sway.Angle = sway * still - own * Math.Clamp(face.Tilt, -35, 35) * 0.8;
        _turn.Angle = turn * still + own * Math.Clamp(face.Turn, -60, 60);
        _move.OffsetX = shiftX + own * Math.Clamp(face.X * 0.5, -0.35, 0.35);
        _move.OffsetY = lift - own * Math.Clamp(face.Y * 0.4, -0.25, 0.25);

        // Face: emotion, blinking, winking, talking.
        // Each sound has its shape: wide for "a" and "e", round for "o" and "u", the lips shut for m, b and p.
        (double Wide, double Open)? shape = mouth switch
        {
            "a" => (1.0, 0.95), "e" => (1.15, 0.45), "o" => (0.7, 0.8), "u" => (0.5, 0.45), "fv" => (0.95, 0.22), "l" => (0.85, 0.6),
            "mbp" or "rest" => (0.0, 0.0), _ => null,
        };
        double open = shape is { } said ? Math.Max(f.MouthO, said.Open) : Math.Max(f.MouthO, speaking * (0.45 + 0.55 * beat));
        double blink = (time + 0.7) % 3.4 < 0.12 ? 0.1 : 1, blinkR = blink;
        if (own >= 0.5 && film!.Follows("mouth")) (shape, open) = (null, face.Mouth * own);
        if (own > 0 && film!.Follows("eyes")) (blink, blinkR) = (blink + (face.EyeL - blink) * own, blinkR + (face.EyeR - blinkR) * own);
        _leftEye.ScaleY = Math.Max(0.08, f.EyeOpen * blink);
        _rightEye.ScaleY = f.Wink ? 0.08 : Math.Max(0.08, f.EyeOpen * blinkR);
        _leftEye.ScaleX = _rightEye.ScaleX = 1 + (f.EyeOpen - 1) * 0.3;
        _pupils.ScaleX = _pupils.ScaleY = f.Pupil;
        _look.OffsetX = lookX;
        _look.OffsetY = lookY + (f.EyeOpen - 1) * 0.02;
        _browsUp.OffsetY = 0.02 + f.BrowY * 0.07 + speaking * 0.04 * Math.Max(0, Math.Sin(time * 2.6)) * e;
        _leftBrow.Angle = 6 - f.BrowTilt * 22;
        _rightBrow.Angle = -6 + f.BrowTilt * 22;
        // Both brows are one piece: raised by how high the filmed ones are together, and slanted by how they differ.
        _browsUp.OffsetY += own * Math.Clamp((face.BrowL + face.BrowR) / 2, -0.8, 1.3) * 0.1;
        (_leftBrow.Angle, _rightBrow.Angle) = (_leftBrow.Angle - own * (face.BrowL - face.BrowR) * 9, _rightBrow.Angle - own * (face.BrowL - face.BrowR) * 9);
        _mouthOpen.ScaleX = open < 0.05 ? 0.001 : shape is { Open: > 0 } wide && f.MouthO < wide.Open ? wide.Wide : 0.75 + 0.35 * open;
        _mouthOpen.ScaleY = Math.Max(0.001, open);
        double curve = Math.Abs(f.Smile) < 0.15 ? 0.15 * Math.Sign(f.Smile == 0 ? 1 : f.Smile) : f.Smile;
        _smile.ScaleY = open < 0.25 ? curve : 0.001;
        _smile.ScaleX = open < 0.25 ? 0.75 + 0.35 * Math.Abs(f.Smile) : 0.001;
        _blush.Color = Color.FromArgb((byte)(200 * Math.Clamp(f.Blush, 0, 1)), 0xFF, 0x7A, 0x90);
        double sweat = Math.Clamp(f.Sweat, 0, 1);
        _sweat.ScaleX = _sweat.ScaleY = _sweat.ScaleZ = sweat;
        _sweat.CenterY = 0.85 - (time % 1.5) * 0.05;

        // Limbs.
        _leftArm.Angle = la; _leftArmFront.Angle = laf;
        _rightArm.Angle = ra; _rightArmFront.Angle = -raf;
        _leftLeg.Angle = ll; _rightLeg.Angle = rl;

        _viewport.Width = size;
        _viewport.Height = size;
        _viewport.Measure(new Size(size, size));
        _viewport.Arrange(new Rect(0, 0, size, size));
        _viewport.UpdateLayout();
        if (_target is null || _target.PixelWidth != size) _target = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        else _target.Clear();
        _target.Render(_viewport);
        var copy = new WriteableBitmap(_target);
        copy.Freeze();
        return copy;
    }

    private static GeometryModel3D Brow(double x, AxisAngleRotation3D rotation, Color colour)
    {
        var material = Material(colour, 0.2);
        var t = new Transform3DGroup();
        t.Children.Add(new ScaleTransform3D(0.2, 0.045, 0.04));
        t.Children.Add(new RotateTransform3D(rotation));
        t.Children.Add(new TranslateTransform3D(x, 0.88, 0.4));
        return new GeometryModel3D(Box(1, 1, 1), material) { BackMaterial = material, Transform = t };
    }

    /// <summary>An arm or a leg: a thin tube from <paramref name="joint"/> along <paramref name="reach"/>, ending in a glove or a shoe.</summary>
    private static Model3DGroup Limb(AxisAngleRotation3D raise, AxisAngleRotation3D? front, Point3D joint, Vector3D reach, Color tube, Color end, bool glove)
    {
        var limb = new Model3DGroup();
        double length = reach.Length;
        var direction = reach / length;
        var down = new Vector3D(0, -1, 0);
        var axis = Vector3D.CrossProduct(down, direction);
        double angle = Vector3D.AngleBetween(down, direction);
        var t = new Transform3DGroup();
        t.Children.Add(new ScaleTransform3D(0.06, length, 0.06));
        t.Children.Add(new TranslateTransform3D(0, -length / 2, 0));
        if (axis.Length > 1e-6) t.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(axis, angle)));
        t.Children.Add(new TranslateTransform3D(joint.X, joint.Y, joint.Z));
        var material = Material(tube, 0.3);
        limb.Children.Add(new GeometryModel3D(Cylinder(14), material) { Transform = t, BackMaterial = material });
        var tip = joint + reach;
        var endScale = glove ? new Vector3D(0.13, 0.13, 0.13) : new Vector3D(0.17, 0.09, 0.26);
        var endAt = glove ? new Vector3D(tip.X, tip.Y, tip.Z) : new Vector3D(tip.X, tip.Y, tip.Z + 0.08);
        limb.Children.Add(Part(Sphere(16, 12), end, 0.5, endScale, endAt));
        var pose = new Transform3DGroup();
        pose.Children.Add(new RotateTransform3D(raise, joint));
        if (front is not null) pose.Children.Add(new RotateTransform3D(front));
        limb.Transform = pose;
        return limb;
    }

    private static Color Darker(Color c, double k) => Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

    private static MaterialGroup Material(Color colour, double shine)
    {
        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(new SolidColorBrush(colour)));
        if (shine > 0) material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb((byte)(100 * shine), 255, 255, 255)), 35));
        return material;
    }

    private static GeometryModel3D Part(MeshGeometry3D mesh, Color colour, double shine, Vector3D scale, Vector3D at)
    {
        var material = Material(colour, shine);
        var transform = new Transform3DGroup();
        transform.Children.Add(new ScaleTransform3D(scale));
        transform.Children.Add(new TranslateTransform3D(at));
        var part = new GeometryModel3D(mesh, material) { Transform = transform };
        // The inside of a closed shape is never seen, and painting it takes as long as painting the outside.
        if (!Closed.TryGetValue(mesh, out _)) part.BackMaterial = material;
        return part;
    }

    /// <summary>Shapes with no opening to see their inside through.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshGeometry3D, object> Closed = new();

    /// <summary>A unit sphere with smooth normals.</summary>
    private static MeshGeometry3D Sphere(int slices, int stacks)
    {
        var mesh = new MeshGeometry3D();
        for (int i = 0; i <= stacks; i++)
        {
            double phi = Math.PI * i / stacks;
            for (int j = 0; j <= slices; j++)
            {
                double theta = 2 * Math.PI * j / slices;
                var n = new Vector3D(Math.Sin(phi) * Math.Cos(theta), Math.Cos(phi), Math.Sin(phi) * Math.Sin(theta));
                mesh.Positions.Add(new Point3D(n.X, n.Y, n.Z));
                mesh.Normals.Add(n);
            }
        }
        for (int i = 0; i < stacks; i++)
        for (int j = 0; j < slices; j++)
        {
            int a = i * (slices + 1) + j, b = a + slices + 1;
            mesh.TriangleIndices.Add(a); mesh.TriangleIndices.Add(a + 1); mesh.TriangleIndices.Add(b);
            mesh.TriangleIndices.Add(b); mesh.TriangleIndices.Add(a + 1); mesh.TriangleIndices.Add(b + 1);
        }
        mesh.Freeze();
        Closed.Add(mesh, mesh);
        return mesh;
    }

    /// <summary>
    /// A word printed round the front of the barrel, between the mouth and the grip: white letters with a thin dark
    /// edge, drawn on a strip that follows the barrel's curve.
    /// </summary>
    private static GeometryModel3D? Label(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        const double top = -0.04, bottom = -0.5, sweep = 1.25; // radians either side of the front
        double r = Radius * 1.006;
        int pw = 640, ph = (int)(pw * (top - bottom) / (2 * sweep * r));
        var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double size = ph * 0.62;
            FormattedText Fit()
            {
                var t = new FormattedText(text.Trim(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, 1.0);
                return t;
            }
            var t = Fit();
            // Keep the word on the part of the barrel that faces the viewer (the middle 70% of the strip).
            while (t.Width > pw * 0.7 && size > 8) { size *= 0.92; t = Fit(); }
            var at = new Point((pw - t.Width) / 2, (ph - t.Height) / 2);
            var outline = t.BuildGeometry(at);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0x10, 0x14, 0x2A)), size * 0.09) { LineJoin = PenLineJoin.Round }, outline);
            dc.DrawGeometry(Brushes.White, null, outline);
        }
        var bitmap = new RenderTargetBitmap(pw, Math.Max(16, ph), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();

        var mesh = new MeshGeometry3D();
        const int slices = 24;
        for (int j = 0; j <= slices; j++)
        {
            double a = -sweep + 2 * sweep * j / slices;
            var n = new Vector3D(Math.Sin(a), 0, Math.Cos(a));
            mesh.Positions.Add(new Point3D(n.X * r, top, n.Z * r)); mesh.Normals.Add(n); mesh.TextureCoordinates.Add(new Point(j / (double)slices, 0));
            mesh.Positions.Add(new Point3D(n.X * r, bottom, n.Z * r)); mesh.Normals.Add(n); mesh.TextureCoordinates.Add(new Point(j / (double)slices, 1));
        }
        for (int j = 0; j < slices; j++)
        {
            int k = j * 2;
            mesh.TriangleIndices.Add(k); mesh.TriangleIndices.Add(k + 1); mesh.TriangleIndices.Add(k + 2);
            mesh.TriangleIndices.Add(k + 1); mesh.TriangleIndices.Add(k + 3); mesh.TriangleIndices.Add(k + 2);
        }
        mesh.Freeze();
        var brush = new ImageBrush(bitmap);
        brush.Freeze();
        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(brush));
        material.Children.Add(new EmissiveMaterial(new ImageBrush(bitmap) { Opacity = 0.35 }));
        return new GeometryModel3D(mesh, material);
    }

    /// <summary>A unit cylinder (radius 1, height 1, centred on the origin, along Y) with smooth sides.</summary>
    private static MeshGeometry3D Cylinder(int slices)
    {
        var mesh = new MeshGeometry3D();
        for (int j = 0; j <= slices; j++)
        {
            double theta = 2 * Math.PI * j / slices;
            var n = new Vector3D(Math.Cos(theta), 0, Math.Sin(theta));
            mesh.Positions.Add(new Point3D(n.X, 0.5, n.Z)); mesh.Normals.Add(n);
            mesh.Positions.Add(new Point3D(n.X, -0.5, n.Z)); mesh.Normals.Add(n);
        }
        for (int j = 0; j < slices; j++)
        {
            int a = j * 2;
            mesh.TriangleIndices.Add(a); mesh.TriangleIndices.Add(a + 2); mesh.TriangleIndices.Add(a + 1);
            mesh.TriangleIndices.Add(a + 1); mesh.TriangleIndices.Add(a + 2); mesh.TriangleIndices.Add(a + 3);
        }
        mesh.Freeze();
        return mesh;
    }

    /// <summary>A unit cone (base radius 1 at y = +0.5, point at y = −0.5).</summary>
    private static MeshGeometry3D Cone(int slices)
    {
        var mesh = new MeshGeometry3D();
        for (int j = 0; j <= slices; j++)
        {
            double theta = 2 * Math.PI * j / slices;
            var n = new Vector3D(Math.Cos(theta), -0.7, Math.Sin(theta));
            n.Normalize();
            mesh.Positions.Add(new Point3D(Math.Cos(theta), 0.5, Math.Sin(theta))); mesh.Normals.Add(n);
            mesh.Positions.Add(new Point3D(0, -0.5, 0)); mesh.Normals.Add(n);
        }
        for (int j = 0; j < slices; j++)
        {
            int a = j * 2;
            mesh.TriangleIndices.Add(a); mesh.TriangleIndices.Add(a + 2); mesh.TriangleIndices.Add(a + 1);
        }
        mesh.Freeze();
        return mesh;
    }

    private static MeshGeometry3D Box(double w, double h, double d)
    {
        var mesh = new MeshGeometry3D();
        double x = w / 2, y = h / 2, z = d / 2;
        var faces = new (Vector3D Normal, Point3D[] Corners)[]
        {
            (new(0, 0, 1), new Point3D[] { new(-x, -y, z), new(x, -y, z), new(x, y, z), new(-x, y, z) }),
            (new(0, 0, -1), new Point3D[] { new(x, -y, -z), new(-x, -y, -z), new(-x, y, -z), new(x, y, -z) }),
            (new(0, 1, 0), new Point3D[] { new(-x, y, z), new(x, y, z), new(x, y, -z), new(-x, y, -z) }),
            (new(0, -1, 0), new Point3D[] { new(-x, -y, -z), new(x, -y, -z), new(x, -y, z), new(-x, -y, z) }),
            (new(1, 0, 0), new Point3D[] { new(x, -y, z), new(x, -y, -z), new(x, y, -z), new(x, y, z) }),
            (new(-1, 0, 0), new Point3D[] { new(-x, -y, -z), new(-x, -y, z), new(-x, y, z), new(-x, y, -z) }),
        };
        foreach (var (normal, c) in faces)
        {
            int start = mesh.Positions.Count;
            foreach (var p in c) { mesh.Positions.Add(p); mesh.Normals.Add(normal); }
            mesh.TriangleIndices.Add(start); mesh.TriangleIndices.Add(start + 1); mesh.TriangleIndices.Add(start + 2);
            mesh.TriangleIndices.Add(start); mesh.TriangleIndices.Add(start + 2); mesh.TriangleIndices.Add(start + 3);
        }
        mesh.Freeze();
        return mesh;
    }
}
