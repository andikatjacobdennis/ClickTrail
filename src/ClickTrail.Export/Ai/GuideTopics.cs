using System.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>A page of the guide on its own subject, read when a video needs it.</summary>
/// <param name="Id">What it is asked for by ("elements").</param>
/// <param name="Summary">What it is about, in one line of the guide's list.</param>
public sealed record GuideTopic(string Id, string Summary, Func<string> Text);

/// <summary>
/// The pages beside the guide: what can be laid over a scene and how it moves, effects, clips, sound, working on a video's
/// file, and a page for each kind of scene in <see cref="SceneFamilies"/>. Names come from the code, so a page never lists
/// what is not there.
/// </summary>
public static partial class GuideTopics
{
    public static IReadOnlyList<GuideTopic> All { get; } = new GuideTopic[]
    {
        new("elements", "labels, bubbles, badges, icons, counters, meters, shapes, pictures, comparisons and more, laid over any scene", Elements),
        new("movement", "how things come in, move and leave; the scene's camera; markers, hit-stops, transitions, a video's style", Movement),
        new("effects", "particles, falling letters, masks, blending, blurs, lenses, old film and other effects on what is beneath", Effects),
        new("shaders", "shader files of your own (HLSL): the surface of a 3D shape, an effect on the picture, a change of scene", Shaders),
        new("characters-3d", "people in a 3D scene: figures and models with a skeleton that walk, sit, reach, hold, speak and dance", Characters3D),
        new("colour", "dark and bright parts, curves, one colour changed, black and white, two pictures matched, dark or bright parts made clear", ColourPage),
        new("drawing", "drawings made by hand, frame by frame: how long each stays, how they play, a sketch that draws itself", Drawings),
        new("clips", "video clips in a scene: slow motion, reverse, labels that follow what moves, a photo pulled straight", Clips),
        new("footage", "a recorded screen: zooms, waiting left out, hidden places, its pointer, the camera and sounds recorded with it, a video you have", RecordedScreens),
        new("pictures", "a title or any text behind what stands in front in a picture; letters filled with a picture or a clip", Pictures),
        new("filmed", "filmed clips put right: shaking, grain, flicker, lines bent by the lens, something painted out, another sky; text and pictures laid on a wall or a screen in them; a drawn character moved by a film of your face", Filmed),
        new("shots", "ready-made shots: a title reveal, a feature list, a big number, a quote, two things side by side", ReadyShots),
        new("sound", "stress, pauses and pace inside the narration, code read aloud, room tone, movement sounds, music by chapter", Sound),
        new("publishing", "titles, short clips, an article, slides, pictures, the page that plays the video, a comment to pin, other versions", Publishing),
        new("course", "a playlist as a course: its page, map and test, what viewers know so far, terms that come back, quizzes, exercises", Course),
        new("languages", "the video in other languages: more sound tracks, a translated copy, and ClickTrail's own words", Languages),
        new("access", "a signer, drawings said in words, a slower voice, easy captions, high contrast, a lesson's length for its level", Access),
        new("files", "versions of a video's file, comparing them, stills, a contact sheet, moving a video with its files, blocks used again", Files),
    }.Concat(SceneFamilies.All.Select(f => new GuideTopic(f.Name, f.Summary, () => Page(f)))).ToList();

    public static GuideTopic? Find(string? id) => id is null ? null : All.FirstOrDefault(t => t.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>One line for each page.</summary>
    public static string List() => string.Join("\n", All.Select(t => $"- \"{t.Id}\": {t.Summary}")) + "\n";

    /// <summary>A page, or what there is when there is none of that name.</summary>
    public static string Read(string id) => Find(id) is { } topic ? topic.Text() : $"There is no page \"{id}\". The pages:\n\n{List()}";

    private static string Page(SceneFamily f) =>
        $"# Scenes of kind \"{f.Name}\"\n\nShows {f.Summary}.\n\n{f.Guide.Trim()}\n\nThe smallest one:\n\n```json\n{{ \"kind\": \"{f.Name}\", \"title\": \"…\", \"narration\": \"…\", \"{f.Name}\": {f.Example} }}\n```\n\n"
        + "Moments (\"at\") are seconds or a word of the narration, { \"word\": \"merge\" }. A scene may also have a title, a caption, a\nsource, elements and a camera, as every scene.\n";

    private static string Names(IEnumerable<string> names) => string.Join(", ", names);

    private static string Elements() => $$"""
        # Elements: things laid over any scene

        elements [{ type, … }] on any scene, at most 60. An element is placed by its middle in shares of the frame (x 0.5, y 0.5
        is the centre; both 0.5 without them). "at" (seconds or { "word": "stack" }) says when it comes in and "until" when it
        has left; without them it stays for the whole scene. A card needs no title when it has elements.

        ## What there is

        - text: text (*accent* and ==highlighter== marks work), style "plain", "panel", "outline", "shadow" or "big" (one key
          sentence), font "regular", "semibold", "bold", "code", "hand" or a name from canvas.fonts { "Name": "file.ttf" }, align, width.
          spoken: true brings each word in as the voice says it. phrases [{ text, at, until, how: "light" | "underline" | "box" |
          "lift" | "alone", color }] marks words of it while they are talked about. sweep: true passes a band of light over it.
          textFill: "sea.mp4" fills its letters with a picture or a clip (page "pictures").
        - bubble: a call-out with text that points at toX, toY (or at what it tracks). badge: a number, a short word or an icon in a circle (shape
          "square" or "hexagon"). chips: items ["fast", "safe"] as labels, style "row" or "column", each at its word. panel: a card with
          an icon, a title in text and items under it.
        - icon: icon is one of: {{Names(Icons.Names)}}. Badges, bubbles and panels take an icon too.
        - counter: value, start, prefix, suffix, decimals, seconds: a number that counts up. timer: seconds on the clock, up: true
          to count up. meter: value 0 to 1 (or to "max"), style "bar", "ring" or "gauge". Numbers follow canvas.numbers: {{Names(NumberStyle.Names)}}.
        - shape: shape "rect", "round", "circle", "triangle", "star", "hexagon", "line", "arrow", "tick", "cross", "underline",
          "strike", "circled", "bracket" or "path" (points [[x, y], …] in shares of the frame, smooth, closed); fill, color, thickness, dashed. A
          line, an arrow and a bubble go to toX, toY.
        - image: image, step (another step's screenshot) or clip; frame "browser", "window", "laptop", "monitor", "phone" or "tablet" with
          title (the address); style "full" covers the whole frame (a cut-away). compare: image and image2 (or step, step2) with a line
          that moves over them: value 0 to 1, labels ["Before", "After"].
        - lower-third: text (a name) and items ["role", "link"], style "bar", "box" or "line". reminder: "Subscribe" with a bell. sticker: an
          emoji in text. logo: the brand's logo.
        - drawing: a small film drawn by hand, frame by frame, or a sketch that draws itself: see the page "drawing".
        - particles, bodies, rope, flag, adjust: see the page "effects".

        ## How each looks

        size (1 is usual), width and height (shares of the frame), rotation, opacity, color, fill, color2 (a blend of two), radius,
        shadow, glow (0 to 1), blur, tilt and lean (turned in depth, in degrees). canvas.light is the side shadows fall to, in
        degrees (90, straight down, is usual).

        ## Together

        id names an element. with: "id" keeps one with another (x and y are then from that one's middle; lag follows a moment
        later). repeat { count, in: "line" | "ring" | "grid", dx, dy, columns, radius, delay } makes copies. trail leaves faint copies
        behind what moves. behind: true puts it behind what the scene shows ("subject": behind what stands in front in its picture, see the
        page "pictures"). formulas { "rotation": "wheel.rotation * 2" } works
        a value out from another element. follow [{ sound: "voice" | "music", scale: 0.1 }] moves it with the sound.

        Use a few, each for a reason: name what the voice names, when it names it. Three or four at once are enough.
        """;

    private static string Movement() => $$"""
        # Movement

        ## Coming in and leaving

        enter and exit: a name, one of {{Names(Entrance.Kinds)}}; for text add what it goes by: "rise letters", "fade words", "rise lines";
        or in full { "kind": "rise", "by": "letter", "seconds": 0.5, "gap": 0.03, "ease": "back" }.

        ## Moves

        moves [{ at, seconds, ease, x, y, width, height, scale, scaleX, scaleY, rotation, opacity, blur, value, tilt, lean, size,
        color, settings }]: each goes from where the last one ended; by: true makes the numbers changes; back: true returns afterwards;
        times repeats it. path [[x, y], …] goes along a curve, face: true turned the way it goes. ease: {{Names(Ease.Names)}}, a curve
        [0.3, 0, 0.1, 1], or a spring { "stiffness": 170, "settle": 0.8 }. origin is the point it turns about ("top-left", …). drift { x, y,
        rotation } keeps it gently moving. squash (0 to 1) stretches it on its way. Overlays take moves too.

        ## The scene's camera

        camera { moves [{ at, seconds, x, y, scale, rotation, ease }], push (a slow move closer: 0.04 over the scene), depth: true (elements
        with depth above 0 are nearer and move more), handheld (0 to 1), jolts [{ at, strength, seconds }] }. canvas.curvedMoves: true
        lets it go from one place to the next on a gentle curve.

        ## Moments with names

        markers [{ name: "drop", at: { "word": "crash" } }] name a moment; anywhere else { "marker": "drop", "after": 0.5 } means half a second
        after it, and "snap": "beat" the nearest beat of the music. hitStops [{ at, seconds: 0.12 }] hold the picture for an instant on
        a strong word (at most {{HitStops.Most}} a video).

        ## From one scene to the next

        transition: "fade", "cut", "slide", "zoom", "wipe", "focus", "duster", "black", "white", "soft-wipe", "circle", "swing" or "pass" (something passes close
        to the camera); "dissolve" (one scene goes into the other in patches), "page" (the scene before turns over like the page of a book) or "ripple" (a ring runs
        out from the last click, as on water, and leaves the new scene behind it); "shader" (a file of your own: see the page "shaders"). transitionSeconds 0.1 to 3 (without it a dissolve takes at least 0.7 seconds, a
        ripple 0.8 and a page 1); transitionFrom {{Names(SceneChanges.Sides)}} or degrees ("30"); transitionAt [0.3, 0.6]: where a ripple or a circle starts,
        in shares of the frame; for soft-wipe transitionShape {{Names(SceneChanges.Shapes)}}. Keep "page" and "ripple" for a few places where they mean something.

        ## A whole video's feel

        "style" at the top level sets movement, transitions, background and sounds to fit together; what you write yourself wins:
        {{string.Join("\n", VideoStyles.All.Select(s => $"- \"{s.Name}\": {s.What}."))}}
        canvas.progress shows how far the video is: "bar", "chapters" (a piece for each) or "ring" (beside the chapter's name), with canvas.progressBar:
        true. It is empty during cards with "role": "intro" and full during cards with "role": "outro" and end screens, so an opening and a closing that
        are the same in every video of a playlist are made only once. canvas.titleSweep and canvas.titleColors ["#F5C23D", "#E76624"] dress card titles; a card with "layout": "chapter" opens a chapter with its
        number. canvas.ease is how things move when they do not say.
        celebrate: "tick" or "sparkles" on a scene (celebrateAt: when) marks the moment a program runs right; keep it for few.
        """;

    private static string Effects()
    {
        var sb = new StringBuilder();
        sb.Append($$"""
            # Effects

            ## On everything beneath: an element of type "adjust"

            { "type": "adjust", "effect": "blur", "value": 0.6, "settings": { "size": 30 } }: value (0 to 1) is how much and can move, and so can every setting: "moves":
            [{ "at": 2, "seconds": 1, "settings": { "size": 4 } }]. width, height and a mask keep it to a part. What has a point (x, y) has it at the element's own place,
            or where the settings say: a lens or a flare goes with its element, and "with": "pointer" lets a lens follow the pointer. Effects and their
            settings (usual values in brackets):


            """);
        foreach (var e in PixelEffects.All)
            sb.Append("- ").Append(e.Name).Append(": ").Append(e.What)
              .Append(e.Settings.Length == 0 ? "" : " — " + string.Join(", ", e.Settings.Select(s => $"{s.Name} [{s.Usual.ToString(System.Globalization.CultureInfo.InvariantCulture)}]{(s.What.Length > 0 ? " " + s.What : "")}"))).Append(".\n");
        sb.Append($$"""

            One effect at a time, for a reason: a blur behind a title, a lens on a small button, old film for a story from long ago. ClickTrail video effects --out
            sheet.png draws them all on one scene, with their settings, to choose from. Light (flare, streaks, glow) needs something darker behind it: on a white
            page it is hardly seen.

            Light round words: accentGlow (0 to 1) on a scene, or on canvas for all, lights the *accent* words of a card's title; in a text element a phrase with
            "how": "glow" is lit while it is said.

            ## Particles and falling things

            - particles { kind: {{Names(ParticleSettings.Kinds)}}; amount (1 is usual, 2 twice as many), burst (all at once) or rate (each second), life, size,
              speed, angle, spread, pull, wind, swirl, colors, seed }, in an element of type "particles". Rain, snow, dust and fog fill the frame unless they are
              given a width and height. The element's value (0 to 1) is how much there is at the moment, and can move: rain that begins.
            - of: "title", or the id of an element: they start from its letters or its outline. Embers rise from a title, sparks fly off a word. A fire stands at
              its element's place, as wide and high as you say.
            - Usual numbers: {{string.Join("; ", ParticleSettings.Kinds.Select(k => $"{k}: {EffectGallery.Usual(ParticleMotion.Full(new ParticleSettings { Kind = k }))}"))}}.
            - bodies { kind: {{Names(BodySettings.Kinds)}}; text (falling letters), count, bounce, grip, pull, floor, walls, delay }: things that fall and come to
              rest on each other.
            - rope (from x, y to toX, toY) and flag (an image, or fill), with wind 0 to 3.

            ## Masks and blending

            mask { shape: {{Names(ElementMask.Shapes)}}, x, y, width, height, soft, outside, with } shows only a part; "with": "id" shows it only where that element is
            drawn (words filled with a picture). blend: normal, screen, multiply, overlay, add, darken, lighten, difference or soft-light.

            """);
        return sb.ToString();
    }

    private static string ColourPage() => $$"""
        # Colour

        All of it is off until it is given. A little is enough: 0.2 is often right, and text must stay easy to read.

        ## look: a whole scene, or the whole video

        preset ({{Names(Looks.Presets)}}), exposure, contrast, saturation, temperature, cube, grain, vignette and lightLeaks are in the guide. And:

        - highlights, shadows (-1 to 1): the bright parts or the dark parts alone. "shadows": 0.5 shows what is in the shade; "highlights": -0.5
          brings back a sky that is too pale.
        - tint (-1 greener to 1 pinker): with temperature, it puts the colour of a light right.
        - curves { all, red, green, blue }: points [in, out] from 0 (black) to 1 (white). { "all": [[0.25, 0.18], [0.75, 0.84]] } is a gentle S:
          darker darks, brighter brights.
        - change [{ from: "#2563EB", to: "#14B8A6", range: 30 }]: one colour becomes another with all its shades; greys and other colours stay. Take
          "from" out of the picture itself. range is how far round the colour wheel it reaches (degrees; the edge is soft).
        - grey { red, yellow, green, cyan, blue, magenta, tint, tintStrength }: black and white, with how bright each colour turns (0 to 1). {} is as the
          eye sees it. Two colours that turn the same grey can be told apart again: { "red": 0.8, "green": 0.3 }. tint "brown", "blue" or a colour.

        ## fix: one picture, screenshot or clip

        - match: "other.png" gives it the colours of another picture: the light, black and white, and how strong its colours are. For screenshots
          of two machines side by side. matchStrength 0 to 1.
        - key "green", "blue" or a colour makes that background clear. key "dark" makes the dark parts clear, so sparks, smoke or light filmed on
          black lie over the scene; "bright" the bright parts, for ink on white paper. keyFrom (0.04): what is clear altogether; keySoft (1): 0.1 cuts a
          hard edge and keeps the rest solid.
        - sharpen, denoise, auto, straighten and corners, as in the guide and in "clips".
        """;

    private static string Clips() => $$"""
        # Clips

        An image element with clip: "demo.mp4" plays it. play { from, to (seconds of the clip), speed (0.25 is slow motion), play: {{Names(ClipPlay.Plays)}},
        between: false (slow motion without pictures made in between), hold: 2 or 3 (a stop-motion look), volume (its own sound, 0 to 1) }.
        style "full" shows it over the whole frame: a cut-away while the voice goes on.
        repair: "steady clean even" puts a shaky, grainy or flickering clip right; it also paints things out and changes the sky (page "filmed").

        track { on: "id of the clip's element", x, y (where the thing is in the clip's picture, 0 to 1), size, at (the second of the clip) } makes an element go
        with something that moves in the clip. A bubble that tracks something points at it. With corners in place of x, y it lies flat on a wall, a sign or
        a screen in the clip, tilted as that is (page "filmed").

        timeCurve [[0, 0], [2, 2], [4, 2.5], [6, 6]] on a scene plays its action slower, faster, held or backward: [second the viewer sees,
        second of the action].

        fix { straighten: 2.5 (degrees), corners: [[x, y] × 4] } sets a tilted photo straight, or a screen photographed at an angle, by
        its four corners.
        """;

    private static string RecordedScreens() => """
        # Recorded screens

        A scene of kind "footage" shows a stretch of a recorded video where a step or image scene shows a still picture. What works on those works on it too:
        zooms, overlays, keys, frames and backgrounds, freezes, speedUps, transitions, captions.

        ```json
        { "schema": "clicktrail.video.v1", "title": "Write a report",
          "screenRecordings": [ { "clip": "screen.mp4", "pointer": "pointer.json", "microphone": { "file": "voice.wav", "start": 0.2 },
            "computer": { "file": "computer.wav", "volume": 0.6 }, "camera": { "file": "camera.mp4", "roomAt": [ 0, 2 ] }, "typing": [ [ 14.2, 19 ] ] } ],
          "pointer": { "size": 1.8, "highlight": "accent", "hideTyping": true },
          "webcam": { "layout": "bubble", "corner": "bottom-right", "background": "blur" },
          "scenes": [
            { "kind": "footage", "chapter": "A new report", "footage": { "from": 0, "to": 12.5 },
              "zooms": [ { "start": 2.4, "x": 168, "y": 74, "width": 304, "height": 171 } ] },
            { "kind": "footage", "chapter": "Its name", "footage": { "from": 12.5, "to": 31 }, "cuts": [ { "start": 8, "end": 11.5 } ],
              "speedUps": [ { "start": 2, "end": 6.5, "rate": 2 } ], "webcam": { "moves": [ { "at": 12, "layout": "full" } ] } } ] }
        ```

        Do not write this by hand: "video from-recording" makes such a file from a recording and "video import" from any .mp4, with what follows worked out.
        Then change what you like.

        ## The recording

        screenRecordings names each recording once: clip (the screen's video), pointer (the pointer's way, when it was recorded apart from the picture),
        microphone, computer and program { file, start, volume (0 to 2) }, camera { file, start, room or roomAt }, typing (stretches in which text was
        typed). start is when a file begins, in seconds of the screen's video. Several recordings each have a name, and a scene's footage says of: "…".

        footage { from, to } is the stretch the scene shows, in seconds of the recording. hold: 1.5 keeps the last picture. voice: false leaves the recorded
        voice out, and the narration is read instead. volume is for the other sounds here. clip: "demo.mp4" shows a file that screenRecordings does not name.
        In a frame narrower than the screen the picture goes along with the pointer and rests at presses; follow: false keeps it still.

        Times in the scene are seconds after "from": of zooms, overlays, freezes, speedUps, and of cuts [{ start, end }], which leave a part out with its sound.
        Everything recorded stays in step with the picture. While the picture stands still or plays faster nothing recorded is heard: use both only where
        nobody speaks. While someone speaks, the computer's sound is lowered.

        ## What the recorded voice says

        A scene's narration is then the text of what is said in it, for captions, chapters and all that waits for a word; wordTimes holds the moments that
        cannot be worked out from the pauses. "video transcribe" writes both, on this computer, when speech to text was downloaded (Settings > Video): for scenes
        without a text, and for the times of those with one. With --again it takes what is said in the place of the text. "video transcribe talk.mp4"
        shows what is said in a file, with its times. Names and rare words are often heard wrongly: put them right in the narration, and leave wordTimes as it is.

        "video tighten" works out zooms, cuts and faster parts for scenes that have none, from the presses, the typing and what changes on the screen.

        ## The pointer

        pointer on the video, and on a scene where it differs: size (1 is as on the screen; 1.6), look ("recorded", "arrow", "hand", "cross", "beam", "pen"),
        color, hidden, hideAfter (seconds of rest), hideTyping, highlight (a disc behind it: a colour or "accent"), rings (at presses; true), smooth (0 to 1;
        0.5). However smooth, at each press it is exactly where it was. A recording without a pointer file has its pointer in the picture: that stays as it is.

        ## The camera

        webcam on the video, and on a scene where it differs: layout ("bubble", "card", "side" beside the screen, "full", "off"), corner, size, border (a colour
        or "none"), shadow, mirror, background ("keep", "blur", "remove"), and on a scene moves [{ at, layout, corner, size, seconds }].
        A bubble or card goes to another corner before the pointer or a press comes under it; fixed: true keeps it where it is.
        blur and remove compare the picture with the empty room: room (a picture) or roomAt [0, 2] (seconds of the camera's video with nobody in it).
        The camera must stand still and the light must stay the same. Look at a few frames before you use it.

        ## Places to hide, and places to see better

        A cover overlay { x, y, width, height } hides a place under a plain box, a blur overlay under coarse squares. points [[x, y, second], …] is where its
        corner is at each moment, so it goes with what scrolls. "video hide" finds e-mail addresses, keys, card numbers and the words you name,
        and writes the covers. It can miss something: look through the whole video before you publish it. It also writes looked [[from, to]] into footage: the
        check names a scene that later shows more of the recording than was looked through.

        A magnifier overlay { x, y, size } shows a place larger (2 is twice as large); without x and y it follows the pointer. width is how wide a
        place it shows, height makes it a rectangle, toX and toY put the glass beside the place. It works on step and image scenes too.

        ## A part recorded again

        "video retake" puts a new recording or video in the place of one scene's, with its own pointer, sounds, zooms and covers. The narration stays when the
        same is said again, and is written anew when it is not (with speech to text); without it, change the narration yourself where something else is said.
        """;

    private static string ReadyShots() => $$"""
        # Ready-made shots

        shot { name, … } on a card (or any scene) makes the elements for you, timed to the words of the narration. Names: {{Names(Shots.Names)}}.

        - title-reveal: title, subtitle. quote: title (the words), subtitle (who said them). big-number: value, prefix, suffix, decimals, title.
        - feature-list, checklist, steps: items (2 to 6), title; each comes in when its first word is said.
        - before-after: image or step, image2 or step2, labels, title. versus: labels ["Array", "List"], items, items2, title.

        { "kind": "card", "narration": "It is forty times faster.", "shot": { "name": "big-number", "value": 40, "suffix": "×", "title": "faster" } }
        """;

    private static string Sound() => """
        # Sound

        ## Inside the narration

        *word* or [stress] before a word says it with weight, [slow] … and [fast] … change the pace until the sentence ends, [soft] lowers the voice, [pause]
        and [pause 1.5] wait. `code` in the narration is read as a person reads it: `x += 1` is "x plus equals 1". None of these marks are
        seen in captions. voice.codePace says code slower (0.9), voice.readCode: false reads it as written.

        ## Your own recordings

        They stay as they are; the video leaves out what you say. voiceCuts [[3.2, 3.9]] on a scene takes parts out (seconds of the recording);
        voice.longestPause: 0.6 shortens longer pauses; voice.denoise: 0.6 takes a steady noise from under the voice. "video tidy" lists the
        long pauses and the sounds that may be an "um", and with --take takes them out.
        wordTimes [{ word: "crash", at: 3.4 }] on a scene sets when a word is said (seconds from when the voice starts), where that was
        worked out wrongly: captions, and all that waits for the word, follow.

        ## Around it

        voice.roomTone: true keeps a very quiet room behind the voice, so silences are not dead. voice.movementSounds: true gives the camera a soft
        whoosh, labels a pop and steps a tick (all quiet). voice.effects gives transitions and overlays theirs.
        music { chapters: { "Recap": "calm" }, byChapter: true (another style for each chapter), wide: true (stereo) }. A scene's music and
        sounds are in the main guide.
        """;

    private static string Publishing() => """
        # What goes with a video

        ## Saved beside every .mp4

        A description to paste (chapters from 0:00, what viewers need, links, key terms, questions with the time of each answer), name.comment.txt (a
        comment to pin), name.publish.txt (what to check and set before it is public), three thumbnails, the captions and a transcript. They use, on the video:

        - url: where the video is published. Its article, comment and course page link to it, each chapter to its own time.
        - tools: ["A code editor", "Version 10 or later"]: what viewers need to follow along.
        - links: [{ "text": "The code", "url": "https://…" }], and links on a scene that starts a chapter, listed under that chapter.
        - question: what to ask viewers at the end of the comment.
        - A scene's chapterLevel: "easy" | "medium" | "hard" shows after the chapter's name, so viewers can skip what they know. A scene's mistake: "Reading an
          empty stack" puts it in the course's list of common mistakes.

        ## Made when asked for

        With the tool video_files, or at the command line after "ClickTrail video": titles (titles and first lines within the sites' lengths), shorts
        (stretches that would make good short clips; --out makes them), revise (a short copy: each chapter's key scenes and the recap), article (the video as a web
        page and Markdown, with stills), slides (a PDF, one scene a page; --notes adds what is said), picture (one scene's drawing as .svg or .png).

        ## Other versions with the same render

        copies: ["short", "square+high-contrast", "slower"] on the video also saves those versions: long, short, square, portrait, master, high-contrast,
        slower and email (a short side of 720 at most, 18 MB at most), or several joined with +.
        encoding: { "megabytes": 25 } keeps every file under that size: the picture gets the best quality that fits, down to one where small text is still clean.

        ## A page that plays the video

        player: true saves name.player.html beside the video: chapters, a transcript to search and click, captions, its questions as buttons, and places to press.
        It asks nothing of any web site, so it works from a folder. scorm: true also packs the page and the video for a learning system, which is told the score.

        A scene's hotspots make places to press on that page (they do nothing in the .mp4 itself):

        ```json
        { "kind": "card", "title": "Save the report", "narration": "Press Save.", "seconds": 5,
          "hotspots": [ { "x": 0.4, "y": 0.6, "width": 0.2, "height": 0.1, "text": "Save", "to": "0:03", "wait": true } ] }
        ```

        x, y, width and height are shares of the frame. to is a chapter's name, "scene 7" or a time; link opens a page instead; at and until (seconds or a spoken
        word) say when it can be pressed; wait: true holds the video until it is.
        """;

    private static string Course() => """
        # A playlist as a course

        ```json
        { "schema": "clicktrail.playlist.v1", "title": "Queues and stacks",
          "course": { "place": true, "recall": true, "quizzes": true },
          "videos": [
            { "title": "What a queue is", "terms": [ { "term": "queue", "meaning": "first in, first out" }, { "term": "head", "meaning": "the one that leaves next" } ],
              "scenes": [ { "kind": "card", "title": "A fair line", "narration": "A queue is a fair line. Its head leaves next.", "chapter": "The idea", "mistake": "Taking from the tail" } ] },
            { "title": "A queue in code", "needs": [ "What a queue is" ],
              "scenes": [ { "kind": "card", "title": "Two methods", "narration": "One adds, one takes.", "chapter": "Adding" } ] } ] }
        ```

        - place: a card after each video's intro, "Video 2 of 12", with what viewers know so far. first and of when the playlist is a part of a longer course;
          known: ["…"] what they knew before it. A video's own place { number, of, known, say } goes first.
        - recall: near each video's end, terms of earlier videos are asked again, 1, 3, 7 and 15 videos later (gaps: [2, 5] for others). A video's own
          recall { terms, at: "end" | "start", seconds, choices, say } goes first.
        - quizzes: a question at the end of each chapter, made from the video's key terms (terms). A video's own quizzes { questions, choices, seconds, say }.
        - needs on a video names the videos or terms to know first: the course map draws what builds on what.
        - exercises on a video: [{ title, task, level: "easy" | "medium" | "hard", hint, start, solution, language, fileName, steps: ["…"] }], easiest first and
          the first one with its steps: a card near the end, the practice files (practice: true) and the cheat sheet have them.

        render_playlist (or "video course playlist.json --out folder", without rendering) writes, beside playlist.md: course.html (every video with its description,
        chapters, terms and files), course-map.svg, flashcards.pdf (cut along the lines), course-test.txt (each answer with its video and time), common-mistakes.md,
        glossary.md (each term, how to say it, and where it is explained) and course-finished.pdf (a page to print and sign).
        """;

    private static string Languages() => """
        # A video in other languages

        ## One more language in the same video

        languages: [{ "code": "fr", "title": "…", "description": "…", "chapters": { "The idea": "L'idée" } }] and each scene's
        translations: { "fr": "…" } add a sound track with its own captions, and the title, description and chapters for video sites that show viewers their
        own. The picture stays as it is. A voice for the language has to be on this computer (list_voices).

        ## A copy in another language

        words video.json --to fr --out words.fr.json gathers everything viewers read or hear in one file, each text once, with where it stands. Fill in each
        "translation" (leave one empty to keep the text), then translate video.json words.fr.json --out video.fr.json makes the video in that language: what is
        timed to a word follows the translated one ("timed" lists those words: give the word of your sentence that says the same). Made again after the video changed, the words
        file keeps the translations it has. With --track, both work for the first way instead: one more language in the same video. A playlist works too.

        - Translate what is meant, not word by word. Narration is heard: short sentences. A text used in several places gets one translation.
        - Keep `code`, {NAMES}, *stars*, ==marks== and [pause] as they are.

        ## ClickTrail's own words

        phrases: { "By the end you can": "À la fin, vous saurez", "Video {0} of {1}": "Vidéo {0} sur {1}" } on the video replaces what ClickTrail writes itself
        (on the cards it makes, under a countdown, in the description). words lists the ones a video uses.
        """;

    private static string Access() => """
        # For viewers who cannot see, hear or follow so easily

        - canvas.easyCaptions: true: a clear font, more space, whole phrases on a solid box, never all in capitals. canvas.soundCues: true writes sounds that
          matter: [click], [calm music].
        - voice.describe: true says what is drawn, in words, on a sound track of its own; a scene's own description is said instead when it has one.
        - voice.slowTrack: 0.85 adds a sound track with the narration read slower, for people learning the language. voice.recordingPace: 0.9 plays
          your own recordings slower, at the same pitch.
        - signer: { "clip": "signer.mp4", "side": "right", "size": 0.24, "fix": { "key": "green" } } shows a signer beside the picture, which is drawn a little smaller, so nothing is
          covered. A scene's own signer: "clip.mp4" is used in its place.
        - copies: ["high-contrast", "slower"] saves a version on plain black or white with bigger captions, and one with a slower voice.
        - Never tell things apart by colour alone. The words on the screen, the captions and the voice should each be enough on their own.

        ## Who it is for

        level: "Beginner" | "Intermediate" | "Advanced" on the video shows on its opening card, and check_video gives advice for that level: minutes at a time
        (and where a long lesson is best split), words a minute, and how many new terms come within a minute.
        """;

    private static string Files() => """
        # Working on a video's file

        Assistants do all of this with the tool video_files; at the command line each is "ClickTrail video …":

        - Each check and render keeps a copy of the composition when it changed: versions video.json lists them; compare video.json --version last (or two
          files) says what changed, scene by scene; restore video.json --version 3 brings one back.
        - contact video.json --out sheet.png puts a frame of every scene on one picture. frames video.json --out folder --from 10 --to 12 --every 5 saves
          frames as pictures.
        - find "stack" --in folder looks through every video in a folder. replace video.json --find "old" --with "new" changes a word in every scene's text
          and code.
        - scenes video.json --copy 3 (or --remove 3, --move 3 --to 1, --join 3, --split 3 --after 2) changes the order; what is timed to words goes along.
        - collect video.json --out folder copies a video with all its files to one folder; relink video.json --in folder finds files that moved.
        - accent video.json takes the brand's accent colour from its logo, strong enough to be read.
        - A scene { "use": "blocks/intro.json", "part": "1-3" or a chapter's name } takes scenes from another video's file: change them there once.
        - authorNote on a scene is a note for whoever works on it, never shown. reviewCopy: true renders with times and scene numbers in the corner, for
          notes from others; contactSheet: true saves the sheet beside the video. canvas.transparent: true leaves the background out, for frames saved
          as PNG.
        """;
}
