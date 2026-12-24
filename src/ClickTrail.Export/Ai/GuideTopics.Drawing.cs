using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

public static partial class GuideTopics
{
    private static string Drawings() => $$"""
        # Drawings made by hand, frame by frame

        An element of type "drawing" is a small film of drawings, laid over any scene. Most are drawn in the video editor ("Draw an animation...",
        Ctrl+Shift+D), which keeps each in a file of its own beside the video: "drawing": "lesson drawings/drawing-1.drawing.json". (A drawing that is
        changed there goes into a new file, so that the one before is not lost.) One can also be written out, when it is simple:

        ```json
        { "kind": "card", "title": "It bounces", "narration": "The ball falls, is pressed flat, and jumps up again.", "elements": [
          { "type": "drawing", "play": { "play": "back-and-forth" }, "drawing": { "width": 1600, "height": 900, "hold": 2, "frames": [
            { "hold": 3, "strokes": [ { "line": "M 1120 200 a 80 80 0 1 0 160 0 a 80 80 0 1 0 -160 0 Z", "color": "#1E293B", "fill": "#F5C23D" } ] },
            { "strokes": [ { "line": "M 1120 300 a 80 80 0 1 0 160 0 a 80 80 0 1 0 -160 0 Z", "color": "#1E293B", "fill": "#F5C23D" } ] },
            { "strokes": [ { "line": "M 1130 520 a 70 92 0 1 0 140 0 a 70 92 0 1 0 -140 0 Z", "color": "#1E293B", "fill": "#F5C23D" } ] },
            { "strokes": [ { "line": "M 1080 760 a 120 50 0 1 0 240 0 a 120 50 0 1 0 -240 0 Z", "color": "#1E293B", "fill": "#F5C23D" } ] } ] } } ] }
        ```

        ## A drawing

        width and height are the paper (1600 by 900 without them), and every number in a line is a place on it. frames are the drawings, one after the
        other (up to {{DrawnFilm.MostFrames}}). strokes are the lines of one, the undermost first: line is where the pen goes, "120 45, 130 50, 142 61", joined by a
        smooth line that keeps sharp corners; a third number says how hard the pen is pressed there (1 is usual, 2 twice as wide). It can also be an SVG
        path ("M 120 45 C … Z"). color, width (8), fill, straight: true (no curves), closed: true (its end joins its start). A stroke with color "none" and a
        fill is a patch without a line. Lines without a color have the element's, or that of the text.

        ## How long each stays

        hold counts the video's pictures: 2 is what drawn films usually do ("on twos"), 3 is calmer, 1 the smoothest. A drawing with a hold of its own
        stays longer (a pause, the moment before a jump) or shorter. same: 1 shows an earlier drawing again by its number, so a blink or a walk needs no
        copies. At 60 pictures a second the holds count every other picture, so it looks as at 30. fps: 24 gives it a speed of its own in every video.
        Beside a file's name, { "file": "splash.drawing.json", "hold": 3 } plays the same file more calmly.

        ## In the scene

        Without x, y and width the paper is as large as the frame allows. "at", "until", moves, exits, glow and shadows are those of every element. play { play:
        {{Names(ClipPlay.Plays.Where(p => p != "stutter"))}}, speed, from, to } plays it again and again, backward, or only a part of it. The scene waits
        until a drawing that plays once is over. enter { "kind": "draw", "seconds": 3 } draws the first drawing line by line, and then it starts to move: with a
        single drawing that is a sketch that draws itself while the voice explains it.

        ## What makes it look alive

        Draw the first and the last position before those between them. Closer together means slower: small steps where a movement begins and ends, large
        ones in the middle. Let things go along an arc, stretch on their way and be pressed flat where they land. A movement needs a small one the other way
        before it. Two or three drawings of the same thing in a loop, each a little different, make a still figure breathe.
        """;
}
