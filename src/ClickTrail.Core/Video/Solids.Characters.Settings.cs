using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>A character in a 3D scene: one of ClickTrail's own figures, or a model with a skeleton.</summary>
public sealed class SolidCharacter
{
    /// <summary>"sample:grown" (the usual), "sample:kid" or "sample:dog", or a model with a skeleton and a skin (.glb, .gltf).</summary>
    public string? Rig { get; set; }
    /// <summary>Where it stands: [x, y] on the ground. Without it they stand side by side.</summary>
    public List<double>? At { get; set; }
    /// <summary>How tall it is (1.73, a child 1.22: one unit is then a metre).</summary>
    public double? Size { get; set; }
    /// <summary>How it is turned to the viewer: "front" (the usual), "three-quarter", "side" or "back".</summary>
    public string? View { get; set; }
    /// <summary>"left" or "right", degrees (0 looks to the viewer, 90 to the right), or the name of what it is turned to.</summary>
    public SolidPlace? Facing { get; set; }
    /// <summary>Its colours by slot: skin, hair, shirt, trousers, shoes, soles, eyes, and what it wears; a dog has coat, ears, nose, eyes, collar and tongue.</summary>
    public Dictionary<string, string>? Colours { get; set; }
    /// <summary>The hair of a sample: "short", "bob", "curly", "bun", "long", "ponytail" or "pigtails" (they swing), or "none".</summary>
    public string? Hair { get; set; }
    /// <summary>What a sample wears over its clothes and what moves of itself: "cape", "scarf", "skirt", "wings" ("do": "flap" beats them). Each has a colour of its own by its name.</summary>
    public List<string>? Wears { get; set; }
    /// <summary>Joints of a model that move of themselves, by their names: a tail, hair, ears. What hangs on them swings too.</summary>
    public List<string>? Swings { get; set; }
    /// <summary>How it feels at the start (an emotion: "happy", "curious" …).</summary>
    public string? Feel { get; set; }
    /// <summary>A shape it holds from the start, in its right hand.</summary>
    public string? Holding { get; set; }
    /// <summary>Poses of its own by name. Each bone is turned by degrees: one number bends it forward; [forward, aside, turn] says more: { "salute": { "upperArmR": [70, 60], "forearmR": 130 } }.</summary>
    public Dictionary<string, Dictionary<string, SolidPlace>>? Poses { get; set; }
    /// <summary>A model whose joints have names of their own: which joint is which bone: { "forearmL": "arm_lower_l" }.</summary>
    public Dictionary<string, string>? Joints { get; set; }
    /// <summary>Its name, written over its head.</summary>
    public string? Label { get; set; }
    /// <summary>false: its mouth stays still when the scene has no "say" (the first character says all the words else).</summary>
    public bool? Talks { get; set; }
}

public sealed partial class SolidStep
{
    /// <summary>It begins with the step before it: two things at once.</summary>
    public bool Together { get; set; }
    /// <summary>Which character does something (the first when not given).</summary>
    public string? Who { get; set; }
    /// <summary>What the character does: walk, run, turn, jump, sit, stand, look, feel, nod, say, reach, point, wave, pose, motion, hold, put, give, fall, flap (wings), lie and wag (a dog), with another one ("target") shake-hands, dance and lift, and more.</summary>
    public string? Do { get; set; }
    /// <summary>Walk, run, jump, put: where to, [x, y], or the name of a shape or a character. Fall: to which side, front (the usual), back, left or right.</summary>
    public SolidPlace? To { get; set; }
    /// <summary>Walk, run: places it passes on its way, [[x, y], …], in a soft curve.</summary>
    public List<List<double>>? Through { get; set; }
    /// <summary>Say: the word the line ends on (or seconds). Pose, think, look: until when it is held.</summary>
    public Moment? Until { get; set; }
    /// <summary>How the character is turned at the end: "front", "three-quarter", "side" or "back".</summary>
    public string? View { get; set; }
    /// <summary>Which way it looks at the end: "left", "right", degrees, or the name of what it is turned to.</summary>
    public SolidPlace? Facing { get; set; }
    /// <summary>Whom or what it looks at, points at, reaches, sits on, speaks to: a character or a shape, with a place on it: "cube top front".</summary>
    public string? Target { get; set; }
    /// <summary>Look, point, reach, put: a place, [x, y, z].</summary>
    public List<double>? Point { get; set; }
    /// <summary>Feel: an emotion ("happy"), or several mixed in "mix".</summary>
    public string? Feel { get; set; }
    /// <summary>Feel: several emotions, each with how much of it: { "happy": 0.6, "surprised": 0.4 }.</summary>
    public Dictionary<string, double>? Mix { get; set; }
    /// <summary>Which hand or eye, its own: "left", "right" or "both".</summary>
    public string? Hand { get; set; }
    /// <summary>Reach: a foot does it, "left" or "right", its own: it steps on what is flat, and touches the rest with its toes.</summary>
    public string? Foot { get; set; }
    /// <summary>Reach: which way the elbow points: "out", "in", "down", "up" or "back".</summary>
    public string? Elbow { get; set; }
    /// <summary>Reach with a foot: which way the knee points: "out", "in" or "front".</summary>
    public string? Knee { get; set; }
    /// <summary>Brows: how far each goes up (1) or down (−1), [left, right].</summary>
    public List<double>? Brows { get; set; }
    /// <summary>Pose: one of the character's own, or stand, hips, cross, think, wave, point, open, shrug, thumbs, cheer, bow, behind.</summary>
    public string? Pose { get; set; }
    /// <summary>Pose, motion: left and right are swapped.</summary>
    public bool Mirror { get; set; }
    /// <summary>Hold, put, give, drop: the shape.</summary>
    public string? Prop { get; set; }
    /// <summary>Colours: new colours by slot, faded in.</summary>
    public Dictionary<string, string>? Colours { get; set; }
    /// <summary>Mouth: a mouth shape by hand (rest, mbp, a, e, o, u, fv, l), held for "seconds".</summary>
    public string? Mouth { get; set; }
    /// <summary>Face: shapes of the face mixed in by hand, each with how much of it (0 to 1): open, wide, round, smile, sad, press, tuck, tongue; a model has its own, by their names. They stay until they are given again.</summary>
    public Dictionary<string, double>? Shapes { get; set; }
    /// <summary>Motion: which recorded movement, by its name in the character's model or in "file".</summary>
    public string? Motion { get; set; }
    /// <summary>Motion: a file with recorded movements of a body (.bvh, .glb, .gltf), or "sample:dance" or "sample:stretch"; the character takes them up with its own proportions.</summary>
    public string? File { get; set; }
    /// <summary>Motion: how fast it goes (1: as it was recorded).</summary>
    public double? Speed { get; set; }
    /// <summary>Jump: how high, as a share of the character's height (0.16).</summary>
    public double? Height { get; set; }
}
