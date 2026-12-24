namespace ClickTrail.Core.Video;

/// <summary>A 3D scene as a short loop for notes: everything has arrived, and it goes round once and begins again where it began.</summary>
public static class SolidLoops
{
    /// <summary>When the loop begins, in seconds into its scene: everything has arrived by then.</summary>
    public const double Begins = 2;
    /// <summary>How far a graph goes to and fro, in degrees: its axes and their numbers are read from one side.</summary>
    public const double Sway = 50;

    /// <summary>Makes the scene ready: what its steps did is there from the start, and from <see cref="Begins"/> on it goes round once in these seconds.</summary>
    public static void Make(Scene scene, double seconds)
    {
        if (scene.Solid is not { } s) throw new ArgumentException("Only a 3D scene (\"kind\": \"solid\") goes round in a loop.");
        (scene.Narration, scene.PauseAfter, scene.Seconds) = (null, null, Begins + seconds + 1);
        // Balls that run along links and shapes that turn by themselves would not be back in time.
        for (int i = 0; i < s.Steps.Count; i++)
        {
            var step = s.Steps[i];
            (step.At, step.Seconds, step.Note, step.Lit, step.Send, step.Spin) = (new Moment { Seconds = 0.02 * (i + 1) }, 0.01, null, null, null, null);
            if (step.Camera is not null) step.Camera.Spin = null;
        }
        // A step that did only that has nothing left to do.
        s.Steps.RemoveAll(x => !SolidChecks.Does(x));
        if (s.Molecule is { } m) m.Spin = 0;
        var camera = s.Camera ??= new SolidCamera();
        camera.Spin = null;
        if (s.Surface is null && s.Axes is null) { camera.Spin = 360 / seconds; return; }
        void Go(double at, double takes, double degrees) => s.Steps.Add(new SolidStep { At = new Moment { Seconds = at }, Seconds = takes, Ease = Ease.Smooth, Camera = new SolidCamera { Circle = degrees } });
        Go(Begins - 0.5, 0.01, -Sway / 2);
        Go(Begins, seconds / 2, Sway);
        Go(Begins + seconds / 2, seconds / 2, -Sway);
    }
}
